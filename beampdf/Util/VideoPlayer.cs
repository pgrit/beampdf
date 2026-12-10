using System.Diagnostics;
using System.Threading;

namespace beampdf;

/// <summary>
/// Plays a set of videos synchronously, mapping their bitmaps to Images.
/// </summary>
public class VideoPlayer
{
    readonly Thread thread;
    readonly Lock videoLock = new();

    List<(Video, IEnumerable<Image>)> activeVideos = [];

    readonly Stopwatch clock = new();

    public VideoPlayer()
    {
        thread = new Thread(Update) { IsBackground = true };
        thread.Start();
    }

    public void SetVideos(IEnumerable<(Video, IEnumerable<Image>)> videos)
    {
        lock (videoLock)
        {
            activeVideos = [.. videos];

            Dispatcher.UIThread.Post(() =>
            {
                foreach (var (vid, imgs) in activeVideos)
                {
                    foreach (var i in imgs)
                        i.Source = vid.CurrentFrame;
                }
            });

            ResetAll();
        }
    }

    /// <summary> Removes all videos from playback </summary>
    public void RemoveAll()
    {
        lock (videoLock)
            activeVideos.Clear();
    }

    public void PauseAll()
    {
        lock (videoLock)
        {
            clock.Stop();
        }
    }

    public bool IsRunning => clock.IsRunning;

    public void ResumeAll()
    {
        lock (videoLock)
        {
            clock.Start();
        }
    }

    public void ResetAll()
    {
        lock (videoLock)
        {
            activeVideos.ForEach(v => v.Item1.Reset());
            clock.Restart();
        }
    }

    void Update()
    {
        while (true)
        {
            double minWait = 100;

            lock (videoLock)
            {
                foreach (var (vid, imgs) in activeVideos)
                {
                    var t = vid.CurrentFrameIndex * vid.FrameTimeMs - clock.ElapsedMilliseconds;
                    if (t > 0)
                    {
                        minWait = double.Min(minWait, t);
                        continue;
                    }

                    if (!vid.DecodeNextFrame())
                        continue;

                    // Update wait time until next frame. Might be negative if we are lagging behind.
                    t = vid.CurrentFrameIndex * vid.FrameTimeMs - clock.ElapsedMilliseconds;
                    minWait = double.Min(minWait, t);

                    var images = imgs;
                    Dispatcher.UIThread.Post(() =>
                    {
                        foreach (var i in images)
                            i.InvalidateVisual();
                    });
                }
            }

            Thread.Sleep((int)double.Max(minWait, 0));
        }
    }
}
