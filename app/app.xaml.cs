using Microsoft.UI.Xaml;

namespace rschat;

public partial class App : Application
{
    // Held so the window is not collected while the app runs.
    Win? win;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        win = new Win();
        win.Activate();
    }
}
