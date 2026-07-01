using Microsoft.UI.Xaml;
using System;
using System.Linq;

namespace directory_copy;

public partial class App : Application
{
    private MainWindow? _window;
    private TrayIconService? _trayIcon;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _trayIcon = new TrayIconService(_window, ExitFromTray);

        var launchPaths = LaunchPathReader.GetLaunchPaths(args.Arguments).ToList();
        if (launchPaths.Count > 0)
        {
            _window.QueuePaths(launchPaths);
        }
    }

    private void ExitFromTray()
    {
        _trayIcon?.Dispose();
        _trayIcon = null;

        _window?.RequestExit();
        Exit();
    }
}
