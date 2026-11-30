using System;
using System.Threading;
using System.Windows;

namespace HdrBrightness;

public partial class App : Application
{
    private const string InstanceName = @"Local\WindowsHdrBrightnessQuicktool";
    private Mutex? instance;
    private EventWaitHandle? activateEvent;
    private RegisteredWaitHandle? activationWait;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool startInTray = Array.Exists(e.Args, arg => arg == "--tray");
        activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Activate");
        instance = new Mutex(false, InstanceName, out bool firstInstance);
        if (!firstInstance)
        {
            if (!startInTray)
                activateEvent.Set();
            Shutdown();
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        activationWait = ThreadPool.RegisterWaitForSingleObject(activateEvent,
            (_, _) => Dispatcher.BeginInvoke(window.OpenPanel), null, Timeout.Infinite, false);

        if (!startInTray)
            window.OpenPanel();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        activationWait?.Unregister(null);
        activateEvent?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}
