using System.Threading;
using Timer = System.Timers.Timer;

namespace beampdf;

public partial class MainWindow : Window
{
    DisplayWindow displayWindow;
    PdfSlide openDoc;
    Timer timer;
    VideoPlayer videoPlayer = new();

    public MainWindow()
    {
        InitializeComponent();

        DataContext = new MainWindowViewModel(this);

        KeyDown += HandleShortcuts;

        timer = new(1000.0);
        timer.Elapsed += (_, _) => UpdateTime();
        timer.Start();
        UpdateTime();

        // Horizontally scroll the thumbnails with the mouse wheel
        SlideStripScrollViewer.PointerWheelChanged += (sender, e) =>
        {
            var oldX = SlideStripScrollViewer.Offset.X;
            SlideStripScrollViewer.Offset = SlideStripScrollViewer.Offset.WithX(
                oldX - 96 * e.Delta.Y
            );
        };

        AddHandler(DragDrop.DropEvent, HandleDrop);

        PenColor1.Foreground = new SolidColorBrush(PenColors[0]);
        PenColor2.Foreground = new SolidColorBrush(PenColors[1]);
        PenColor3.Foreground = new SolidColorBrush(PenColors[2]);
        PenColor4.Foreground = new SolidColorBrush(PenColors[3]);
        PenLaser.Foreground = new SolidColorBrush(PenColors[4]);
    }

    protected override void OnResized(WindowResizedEventArgs e)
    {
        base.OnResized(e);
        _ = RenderCurrentPage();
    }

    Point? cropA,
        cropB;
    bool isCropUpdating;

    // true if we are currently showing a cropped version
    bool isCropped = false;

    void UpdateCrop()
    {
        if (!isCropUpdating)
        {
            CropMarker.IsVisible = false;
            return;
        }

        // Hide the crop if it does not contain at least one pixel
        var cropSize = cropB.Value - cropA.Value;
        if (cropSize.X == 0 || cropSize.Y == 0)
            CropMarker.IsVisible = false;
        else
        {
            Canvas.SetLeft(CropMarker, Math.Min(cropA.Value.X, cropB.Value.X));
            Canvas.SetTop(CropMarker, Math.Min(cropA.Value.Y, cropB.Value.Y));
            CropMarker.Width = Math.Abs(cropSize.X);
            CropMarker.Height = Math.Abs(cropSize.Y);
            CropMarker.IsVisible = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (isCropped)
            return;

        var point = e.GetCurrentPoint(PresenterPanel);

        UpdateLaser(point);

        if (
            !point.Properties.IsRightButtonPressed
            && !(point.Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.Control)
        )
        {
            if (isCropUpdating)
            {
                isCropUpdating = false;
                UpdateCrop();
            }
        }
        else
        {
            if (isCropUpdating)
            {
                cropB = point.Position;
            }
            else
            {
                cropA = point.Position;
                cropB = point.Position;
                isCropUpdating = true;
            }
            UpdateCrop();
        }
    }

    private void UpdateLaser(PointerPoint point)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            if (vm.LaserPointerEnabled)
            {
                displayWindow?.LaserPointer.IsVisible = true;
                LaserPointer.IsVisible = true;
            }
            else
            {
                displayWindow?.LaserPointer.IsVisible = false;
                LaserPointer.IsVisible = false;
            }
        }

        if (point.Pointer.Type == PointerType.Pen)
            return;

        Canvas.SetLeft(LaserPointer, point.Position.X - LaserPointer.Width / 2);
        Canvas.SetTop(LaserPointer, point.Position.Y - LaserPointer.Height / 2);

        if (displayWindow == null)
            return;

        double relX = point.Position.X / DrawingArea.Bounds.Width;
        relX *= displayWindow.RenderTarget.Bounds.Width;
        relX += displayWindow.RenderTarget.Bounds.Left;

        double relY = point.Position.Y / DrawingArea.Bounds.Height;
        relY *= displayWindow.RenderTarget.Bounds.Height;
        relY += displayWindow.RenderTarget.Bounds.Top;

        Canvas.SetLeft(displayWindow.LaserPointer, relX - displayWindow.LaserPointer.Width / 2);
        Canvas.SetTop(displayWindow.LaserPointer, relY - displayWindow.LaserPointer.Height / 2);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (
            e.InitialPressMouseButton == MouseButton.Right
            || e.InitialPressMouseButton == MouseButton.Left
                && e.KeyModifiers == KeyModifiers.Control
        )
        {
            isCropUpdating = false;
            UpdateCrop();

            var cropSize = (cropB ?? default) - (cropA ?? default);
            if (isCropped || cropSize.X == 0 || cropSize.Y == 0)
            {
                _ = RenderCurrentPage();
                return;
            }

            var uA = (cropA.Value.X - MarkerCanvas.Bounds.Left) / MarkerCanvas.Bounds.Size.Width;
            var uB = (cropB.Value.X - MarkerCanvas.Bounds.Left) / MarkerCanvas.Bounds.Size.Width;
            var vA = (cropA.Value.Y - MarkerCanvas.Bounds.Top) / MarkerCanvas.Bounds.Size.Height;
            var vB = (cropB.Value.Y - MarkerCanvas.Bounds.Top) / MarkerCanvas.Bounds.Size.Height;
            var uMin = Math.Min(uA, uB);
            var vMin = Math.Min(vA, vB);
            var uMax = Math.Max(uA, uB);
            var vMax = Math.Max(vA, vB);

            // Make sure the crop is not updating while we render it
            isCropped = true;
            ShowCrop(uMin, vMin, uMax, vMax);
        }
    }

    Rect crop;

    private void ShowCrop(double uMin, double vMin, double uMax, double vMax)
    {
        if (openDoc == null)
            return;

        // Map given relative position to page coordinate
        float x0 = (float)(openDoc[curPage].Rect.X0 + uMin * openDoc[curPage].Rect.Width);
        float x1 = (float)(openDoc[curPage].Rect.X0 + uMax * openDoc[curPage].Rect.Width);
        float y0 = (float)(openDoc[curPage].Rect.Y0 + vMin * openDoc[curPage].Rect.Height);
        float y1 = (float)(openDoc[curPage].Rect.Y0 + vMax * openDoc[curPage].Rect.Height);

        crop = new(new Point(x0, y0), new Point(x1, y1));

        var presenterBounds = MainView.Bounds;
        var w = presenterBounds.Width;
        var h = presenterBounds.Height;

        if (displayWindow != null && double.IsFinite(displayWindow.Width))
        {
            w = displayWindow.Width;
            h = displayWindow.Height;
        }

        double aspect = double.Abs((y1 - y0) / (x1 - x0));

        var scaling = GetTopLevel(this).RenderScaling;
        openDoc
            .RenderPage(curPage, new(x0, y0, x1, y1), w, h, scaling)
            .ContinueWith(
                (task) =>
                {
                    var bmp = task.Result;
                    Dispatcher.UIThread.Post(() =>
                    {
                        displayWindow?.RenderTarget.Source = bmp;
                        PresenterRenderTarget.Source = bmp;

                        UpdateDrawingArea((float)aspect);

                        // Schedule a no-op to sync with the layout update
                        // Placing the images requires the size of the page to be known
                        Dispatcher.UIThread.Invoke(() => { }, DispatcherPriority.Loaded);

                        CropVideoView();
                    });
                }
            );
    }

    void CropVideoView()
    {
        if (openDoc == null || !isCropped)
            return;

        VideoContainer.Height = PresenterRenderTarget.Height;

        var vid = openDoc.GetVideos(curPage);

        VideoContainer.Children.Clear();
        displayWindow?.VideoContainer.Children.Clear();

        var x0 = crop.Left;
        var x1 = crop.Right;
        var y0 = crop.Top;
        var y1 = crop.Bottom;

        List<(Video, IEnumerable<Image>)> videoMap = [];
        foreach (var v in vid)
        {
            double x = (v.Info.X - x0) / (x1 - x0);
            double y = (v.Info.Y - y0) / (y1 - y0);
            double w = v.Info.W / (x1 - x0);

            List<Image> images = [];

            Image img = new();
            images.Add(img);
            VideoContainer.Children.Add(img);

            void Place(Rect bounds, Image img)
            {
                img.Width = bounds.Width * w;
                img.Height = v.Video.Height / (double)v.Video.Width * bounds.Width * w;
                Canvas.SetLeft(img, x * bounds.Width);
                Canvas.SetTop(img, y * bounds.Height);
            }

            // Position the video view
            Place(PresenterRenderTarget.Bounds, img);

            if (displayWindow != null)
            {
                Image img2 = new();
                images.Add(img2);

                displayWindow.VideoContainer.Children.Add(img2);
                Place(displayWindow.RenderTarget.Bounds, img2);
            }

            videoMap.Add((v.Video, images));
        }

        videoPlayer.SetVideos(videoMap);
    }

    private void HandleDrop(object sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (files == null)
            return;

        // Load the first file that is valid
        foreach (var file in files)
        {
            if (File.Exists(file.Path.LocalPath))
            {
                _ = OpenDocument(file.Path.LocalPath);
                break;
            }
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        timer.Stop();
    }

    int pageInput = 0;
    int numPageInput = 0;

    DateTime? presentStart;

    void UpdateTime()
    {
        try
        {
            if (presentStart.HasValue)
            {
                var elapsed = DateTime.Now - presentStart;

                Dispatcher.UIThread.Invoke(() =>
                {
                    PresentTime.Text = elapsed.Value.ToString(@"hh\:mm\:ss");
                });
            }
            else
            {
                Dispatcher.UIThread.Invoke(() =>
                {
                    PresentTime.Text = "--:--:--";
                });
            }

            Dispatcher.UIThread.Invoke(() =>
            {
                SystemTime.Text = DateTime.Now.ToString("HH:mm");
            });
        }
        catch (TaskCanceledException)
        {
            // Occurs if the window closed between invoking this timer and dispatching the UI call => ignore
        }
    }

    public readonly uint[] PenColors = [0xff137DB3, 0xffD4652E, 0xff0EC299, 0xffFFD166, 0xffC21038];

    public void OnPenSelected()
    {
        var dc = DataContext as MainWindowViewModel;
        DrawingArea.PenColor = PenColors[dc.SelectedPen];
        DrawingArea.IsLaserMode = dc.PenLaserSelected;
    }

    void HandleShortcuts(object sender, KeyEventArgs e)
    {
        // Jumping to slides by number
        // TODO display current number input in a text field (+ hint at this feature and Enter key to confirm)
        if (int.TryParse(e.KeySymbol, out int n))
        {
            pageInput *= 10;
            pageInput += n;
            numPageInput++;
        }
        else if (numPageInput > 0 && e.Key == Key.Enter)
        {
            curPage = openDoc.GetLastPageOfSlide(pageInput);

            _ = RenderCurrentPage();
            pageInput = 0;
            numPageInput = 0;
        }
        else
        {
            pageInput = 0;
            numPageInput = 0;
        }

        if (e.Key == Key.Right || e.Key == Key.Next)
            NextSlide();
        else if (e.Key == Key.Left || e.Key == Key.Prior)
            PreviousSlide();

        // Selecting output display
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            if (e.Key >= Key.D1 && e.Key <= Key.D9)
            {
                int i = e.Key - Key.D1;
                ShowSlides(i);
            }
        }

        if (e.Key == Key.Escape)
            CloseSlides();

        if (e.Key == Key.OemPeriod)
            videoPlayer.ResetAll();

        if (e.Key == Key.OemComma)
            if (videoPlayer.IsRunning)
                videoPlayer.PauseAll();
            else
                videoPlayer.ResumeAll();

        // Duplicate some button hotkeys so they trigger when the
        // DisplayWindow has focus
        if (e.Key == Key.Back)
            DrawingArea.Clear();
        var dc = DataContext as MainWindowViewModel;
        if (e.Key == Key.L)
            dc.PenLaserSelected = true;
        if (e.Key == Key.Z || e.Key == Key.Y)
            dc.Pen1Selected = true;
        if (e.Key == Key.X)
            dc.Pen2Selected = true;
        if (e.Key == Key.C)
            dc.Pen3Selected = true;
        if (e.Key == Key.V)
            dc.Pen4Selected = true;
    }

    void Present_Click(object sender, RoutedEventArgs eventArgs)
    {
        ShowSlides();
    }

    void ResetCrop_Click(object sender, RoutedEventArgs eventArgs)
    {
        _ = RenderCurrentPage();
    }

    void ClearDrawing_Click(object sender, RoutedEventArgs eventArgs)
    {
        DrawingArea.Clear();
    }

    void CloseSlides()
    {
        displayWindow?.Close();
        DrawingArea.SyncTarget = null;
    }

    void ShowSlides(int screenIdx = -1)
    {
        displayWindow?.Close();
        displayWindow = new() { ShowActivated = false };
        displayWindow.Show(this);

        displayWindow.KeyDown += HandleShortcuts;

        Screen screen = Screens.Primary;
        if (screenIdx < 0)
        {
            // If there is more than one screen, pick the first non-primary one
            for (int i = 0; i < Screens.ScreenCount; ++i)
            {
                if (!Screens.All[i].IsPrimary)
                {
                    screen = Screens.All[i];
                    break;
                }
            }
        }
        else if (screenIdx < Screens.ScreenCount)
        {
            screen = Screens.All[screenIdx];
        }

        displayWindow.Position = screen.WorkingArea.Position;

        // Only toggle fullscreen once we're sure the Window is positioned
        // This is required on Linux, without it fullscreen just uses a
        // random screen
        displayWindow.Activated += (_, _) =>
        {
            displayWindow.WindowState = WindowState.FullScreen;
        };
        displayWindow.Activate();

        DrawingArea.SyncTarget = displayWindow?.Overlay;

        displayWindow.Resized += (_, _) =>
        {
            _ = RenderCurrentPage();
        };
        _ = RenderCurrentPage();
    }

    int curPage = 0;

    void NextSlide()
    {
        curPage++;
        _ = RenderCurrentPage();
    }

    void PreviousSlide()
    {
        curPage--;
        if (curPage < 0)
            curPage = 0;
        _ = RenderCurrentPage();
    }

    int lastPage = -1;

    public static readonly SolidColorBrush ThumbHighlightColor = new(0xffd3642d);

    void UpdateDrawingArea(double? aspect = null)
    {
        if (!aspect.HasValue)
            aspect = openDoc[curPage].Rect.Height / openDoc[curPage].Rect.Width;

        DrawingArea.SetAspectRatio(aspect.Value);
        MarkerCanvas.Height = aspect.Value * MarkerCanvas.Bounds.Width;
    }

    async Task RenderCurrentPage()
    {
        if (openDoc == null)
            return;

        // Disable any ongoing crop
        isCropped = false;

        if (curPage >= openDoc.NumPages)
            curPage = openDoc.NumPages - 1;

        if (curPage > 0 && !presentStart.HasValue)
            presentStart = DateTime.Now;

        var scaling = GetTopLevel(this).RenderScaling;

        if (displayWindow != null && double.IsFinite(displayWindow.Width))
        {
            displayWindow.RenderTarget.Source = await openDoc.RenderPage(
                curPage,
                null,
                displayWindow.Width,
                displayWindow.Height,
                scaling
            );
        }

        var presenterBounds = MainView.Bounds;
        PresenterRenderTarget.Source = await openDoc.RenderPage(
            curPage,
            null,
            presenterBounds.Width,
            presenterBounds.Height,
            scaling,
            true
        );

        // display preview of next page
        if (curPage + 1 < openDoc.NumPages)
        {
            var previewBounds = PreviewRenderTarget.GetVisualParent().Bounds;
            PreviewRenderTarget.Source = await openDoc.RenderPage(
                curPage + 1,
                null,
                previewBounds.Width,
                previewBounds.Height,
                scaling
            );
        }
        else
        {
            PreviewRenderTarget.Source = null;
        }

        UpdateDrawingArea();

        // Highlight thumbnail
        if (thumbnails != null)
        {
            if (lastPage >= 0 && lastPage < thumbnails.Length)
                thumbnails[lastPage].Background = Brushes.Transparent;
            thumbnails[curPage].Background = ThumbHighlightColor;

            // Compute scroll position to center this slide
            double x = thumbnails[curPage].Bounds.X;
            double w = SlideStripScrollViewer.Bounds.Width;
            double offset = x - 0.5 * w; // how much to scroll to the right
            SlideStripScrollViewer.Offset = new(offset, 0);
        }
        lastPage = curPage;

        // Display speaker notes
        SpeakerNotes.Text = openDoc.TryGetSpeakerNote(curPage);

        // If there is a video here, play it
        var vid = openDoc.GetVideos(curPage);

        VideoContainer.Children.Clear();
        displayWindow?.VideoContainer.Children.Clear();

        List<(Video, IEnumerable<Image>)> videoMap = [];
        foreach (var v in vid)
        {
            double x = v.Info.X / openDoc[curPage].Rect.Width;
            double y = v.Info.Y / openDoc[curPage].Rect.Height;
            double w = v.Info.W / openDoc[curPage].Rect.Width;

            List<Image> images = [];

            Image img = new();
            images.Add(img);
            VideoContainer.Children.Add(img);

            void Place(Rect bounds, Image img)
            {
                img.Width = bounds.Width * w;
                img.Height = v.Video.Height / (double)v.Video.Width * bounds.Width * w;
                Canvas.SetLeft(img, x * bounds.Width);
                Canvas.SetTop(img, y * bounds.Height);
            }

            // Position the video view
            Place(PresenterRenderTarget.Bounds, img);

            if (displayWindow != null)
            {
                Image img2 = new();
                images.Add(img2);

                displayWindow.VideoContainer.Children.Add(img2);
                Place(displayWindow.RenderTarget.Bounds, img2);
            }

            videoMap.Add((v.Video, images));
        }

        videoPlayer.SetVideos(videoMap);
    }

    void ResetTimerBtn_Click(object sender, RoutedEventArgs eventArgs)
    {
        presentStart = DateTime.Now;
    }

    async void LoadRecentBtn_Click(object sender, RoutedEventArgs eventArgs)
    {
        var picker = new RecentFilePicker();
        await picker.ShowDialog(this);
        if (picker.SelectedFilename != null)
        {
            await OpenDocument(picker.SelectedFilename);
        }
    }

    FileSystemWatcher pdfWatcher;
    bool isReloading;

    async Task OpenDocument(string filename)
    {
        openDoc?.Dispose();
        openDoc = new(filename);

        RecentFilePicker.AddFile(filename, DateTime.Now);

        curPage = 0;
        await PopulateImageStrip();
        await RenderCurrentPage();

        // Watch the PDF file for changes
        FileInfo f = new(filename);
        pdfWatcher?.Dispose();
        pdfWatcher = new(f.Directory.FullName, f.Name);
        pdfWatcher.Changed += async (sender, args) =>
        {
            // Check if we are already reacting to a change event
            if (Interlocked.Exchange(ref isReloading, true))
                return;

            DateTime readTime;
            retry:
            try
            {
                // Wait for the file size to stabilize. We might have reacted
                // to the initial creation of an empty file (typst uses
                // std::fs::write which is a create, then write op)
                // So we might be still mid-write on larger files
                const int debounceDelay = 30;
                while (true)
                {
                    var len0 = new FileInfo(filename).Length;
                    await Task.Delay(debounceDelay);
                    var len1 = new FileInfo(filename).Length;
                    if (len1 == len0 && len1 > 0)
                        break;
                }

                readTime = new FileInfo(filename).LastWriteTime;
                openDoc.Reload();
            }
            catch
            {
                // We assume that a once-valid file will eventually be valid again
                goto retry;
            }

            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await PopulateImageStrip();
                await RenderCurrentPage();
            });

            // If we took our sweet time, might have a new change waiting
            // But the corresponding event got discarded
            if (readTime != new FileInfo(filename).LastWriteTime)
                goto retry;

            Interlocked.Exchange(ref isReloading, false);
        };
        pdfWatcher.EnableRaisingEvents = true;
        pdfWatcher.NotifyFilter = NotifyFilters.LastWrite;
    }

    async void LoadPdfBtn_Click(object sender, RoutedEventArgs eventArgs)
    {
        var files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions { Title = "Open PDF", AllowMultiple = false }
        );

        if (files.Count == 1)
        {
            _ = OpenDocument(files[0].Path.LocalPath);
        }

        // Return focus to the parent window so our key bindings keep working
        Focus();
    }

    StackPanel[] thumbnails;

    async Task PopulateImageStrip()
    {
        SlideStrip.Children.Clear();
        thumbnails = null;

        List<StackPanel> panels = [];
        double size = 0.0;
        for (int i = 0; i < openDoc.NumPages; ++i)
        {
            if (
                i > 0
                && i < openDoc.NumPages - 1
                && openDoc.GetSlideNumber(i) == openDoc.GetSlideNumber(i + 1)
            )
            {
                panels.Add(panels[^1]); // Duplicate the reference for easy lookup later
                continue;
            }

            var scaling = GetTopLevel(this).RenderScaling;
            var bmp = await openDoc.RenderPage(i, null, 96, 96, scaling);

            // shrink (or grow) height to snugly fit the biggest thumbnails
            double aspect = openDoc[curPage].Rect.Height / openDoc[curPage].Rect.Width;
            double tHeight = 96 * aspect;
            size = Math.Max(size, tHeight + 21);

            int pageNum = i;
            void jumpTo()
            {
                curPage = pageNum;
                _ = RenderCurrentPage();
            }

            StackPanel stack = new() { Margin = new(0, 0, 4, 0) };
            var img = new Image()
            {
                Width = 96,
                Height = 96 * aspect,
                Source = bmp,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            var txt = new TextBlock()
            {
                Width = 96,
                TextAlignment = TextAlignment.Center,
                Text = $"{openDoc.GetSlideNumber(i)}",
                Margin = new(0, 1, 0, 0),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            img.PointerReleased += (_, _) => jumpTo();
            txt.PointerReleased += (_, _) => jumpTo();
            stack.Children.Add(img);
            stack.Children.Add(txt);
            SlideStrip.Children.Add(stack);

            panels.Add(stack);
        }
        SlideStrip.Height = size;
        (SlideStrip.Parent as Control).Height = size;
        thumbnails = [.. panels];
    }
}
