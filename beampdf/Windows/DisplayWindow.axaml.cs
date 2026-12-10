namespace beampdf;

public partial class DisplayWindow : Window
{
    public DisplayWindow()
    {
        InitializeComponent();

        ExtendClientAreaToDecorationsHint = true;
        WindowDecorations = WindowDecorations.None;

        SleepInhibitor.Inhibit();
    }
}
