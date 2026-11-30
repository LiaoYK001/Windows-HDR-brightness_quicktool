using System;
using System.Threading;
using HdrBrightness;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool startInTray = Array.Exists(args, arg => arg == TrayMessages.TrayArgument);
        using var instance = new Mutex(false, @"Local\WindowsHdrBrightnessQuicktool.Tray", out bool first);
        if (first)
            return new TrayHost().Run(startInTray);

        if (startInTray)
            return 0;

        // The first launch may still be creating its window.
        for (int attempt = 0; attempt < 80; attempt++)
        {
            nint window = TrayMessages.FindHost();
            if (window != 0)
            {
                TrayHost.GrantForeground(window);
                return TrayMessages.PostMessageW(window, TrayMessages.OpenPanel) ? 0 : 1;
            }
            Thread.Sleep(25);
        }

        return 1;
    }
}
