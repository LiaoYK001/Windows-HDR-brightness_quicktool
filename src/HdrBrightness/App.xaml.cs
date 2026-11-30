using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace HdrBrightness;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Array.Exists(e.Args, arg => arg == TrayMessages.PanelArgument))
        {
            if (File.Exists(StartupRegistration.LauncherPath))
                Process.Start(StartupRegistration.LauncherPath)?.Dispose();
            Shutdown();
            return;
        }

        nint tray = TrayMessages.FindHost();
        if (tray == 0)
        {
            Shutdown();
            return;
        }

        var panel = new MainWindow(tray);
        MainWindow = panel;
        if (panel.RegisterWithTray())
            panel.OpenPanel();
        else
            Shutdown();
    }
}
