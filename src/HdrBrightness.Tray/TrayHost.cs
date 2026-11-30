using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace HdrBrightness;

internal sealed unsafe partial class TrayHost
{
    private const uint TrayCallback = 0x8100;
    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const uint WmHotkey = 0x0312;
    private const uint WmLeftButtonUp = 0x0202;
    private const uint WmContextMenu = 0x007B;
    private const uint NinSelect = 0x0400;
    private const uint NinKeySelect = 0x0401;
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NimSetVersion = 4;
    private const int OpenId = 1;
    private const int IncreaseId = 2;
    private const int DecreaseId = 3;
    private const int ExitMenuId = 4;
    private const uint ControlAltNoRepeat = 0x4003;
    private const int Step = 5;

    private static TrayHost? current;
    private nint window;
    private nint smallIcon;
    private nint panelWindow;
    private Process? panelProcess;
    private uint taskbarCreated;
    private int hotkeyError;
    private bool english;
    private bool exiting;

    public int Run(bool startInTray)
    {
        current = this;
        var preferences = Preferences.Load();
        english = preferences.IsEnglish;

        nint module = GetModuleHandleW(null);
        var windowClass = new WindowClass
        {
            Instance = module,
            Procedure = &WindowProcedure,
            ClassName = TrayMessages.WindowClass,
        };
        taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        if (RegisterClassW(ref windowClass) == 0)
            return 1;

        window = CreateWindowExW(0x80, TrayMessages.WindowClass, "", 0, 0, 0, 0, 0, 0, 0, module, 0);
        if (window == 0)
            return 1;

        ExtractIconExW(Environment.ProcessPath!, 0, null, out smallIcon, 1);
        AddIcon();
        hotkeyError = ConfigureHotkeys(preferences.HotkeysEnabled);
        if (!startInTray)
            OpenPanel();

        int result;
        while ((result = GetMessageW(out var message, 0, 0, 0)) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessageW(ref message);
        }

        if (smallIcon != 0)
            DestroyIcon(smallIcon);
        panelProcess?.Dispose();
        return result < 0 ? 1 : 0;
    }

    private void OpenPanel()
    {
        if (exiting)
            return;
        if (panelWindow != 0 && IsWindow(panelWindow))
        {
            GrantForeground(panelWindow);
            TrayMessages.PostMessageW(panelWindow, TrayMessages.OpenPanel);
            return;
        }
        if (panelWindow == 0 && panelProcess is { HasExited: false })
            return;

        panelWindow = 0;
        panelProcess?.Dispose();
        panelProcess = null;
        try
        {
            panelProcess = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(AppContext.BaseDirectory, "HdrBrightness.Panel.exe"),
                Arguments = TrayMessages.PanelArgument,
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false,
            });
            if (panelProcess is not null)
                TrayMessages.AllowSetForegroundWindow((uint)panelProcess.Id);
        }
        catch (Win32Exception)
        {
            MessageBoxW(window,
                english ? "Could not open the brightness panel. Keep both EXE files in the same folder."
                        : "无法打开亮度面板。请将两个 EXE 文件放在同一个文件夹中。",
                TrayMessages.Title(english), 0x10);
        }
    }

    internal static void GrantForeground(nint target)
    {
        GetWindowThreadProcessId(target, out uint processId);
        if (processId != 0)
            TrayMessages.AllowSetForegroundWindow(processId);
    }

    private int ConfigureHotkeys(bool enabled)
    {
        UnregisterHotKey(window, OpenId);
        UnregisterHotKey(window, IncreaseId);
        UnregisterHotKey(window, DecreaseId);
        if (!enabled || (RegisterHotKey(window, OpenId, ControlAltNoRepeat, 0x42) &&
                         RegisterHotKey(window, IncreaseId, ControlAltNoRepeat, 0x21) &&
                         RegisterHotKey(window, DecreaseId, ControlAltNoRepeat, 0x22)))
            return 0;

        int error = Marshal.GetLastPInvokeError();
        ConfigureHotkeys(false);
        return error;
    }

    private void AdjustBrightness(int delta)
    {
        if (panelWindow != 0 && TrayMessages.PostMessageW(panelWindow, TrayMessages.AdjustBrightness, delta))
            return;

        try
        {
            var display = DisplayController.SelectDisplay(DisplayController.GetDisplays(), Preferences.Load().MonitorDevicePath);
            if (display is not { HdrActive: true })
                return;
            int currentLevel = DisplayController.ReadBrightness(display);
            int target = Math.Clamp(currentLevel + delta, 0, 100);
            if (target != currentLevel)
                DisplayController.WriteBrightness(display, target);
        }
        catch (Win32Exception)
        {
            // A target can disappear between enumeration and adjustment.
        }
    }

    private NotifyIconData IconData()
    {
        var data = new NotifyIconData
        {
            Size = (uint)sizeof(NotifyIconData),
            Window = window,
            Id = 1,
            Flags = 0x87, // NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP
            Callback = TrayCallback,
            Icon = smallIcon != 0 ? smallIcon : LoadIconW(0, 32512),
        };
        TrayMessages.Title(english).AsSpan().CopyTo(new Span<char>(data.Tip, 128));
        return data;
    }

    private void AddIcon()
    {
        var data = IconData();
        if (Shell_NotifyIconW(NimAdd, ref data))
        {
            data.Version = 4;
            Shell_NotifyIconW(NimSetVersion, ref data);
        }
    }

    private void ShowMenu()
    {
        nint menu = CreatePopupMenu();
        if (menu == 0)
            return;

        try
        {
            AppendMenuW(menu, 0, OpenId, english ? "Open brightness panel" : "打开亮度面板");
            AppendMenuW(menu, 0, ExitMenuId, TrayMessages.ExitLabel(english));
            GetCursorPos(out var point);
            SetForegroundWindow(window);
            uint command = TrackPopupMenu(menu, 0x0102, point.X, point.Y, 0, window, 0);
            TrayMessages.PostMessageW(window, 0);
            if (command == OpenId)
                OpenPanel();
            else if (command == ExitMenuId)
                Quit();
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void Quit()
    {
        if (exiting)
            return;
        exiting = true;
        if (panelWindow != 0)
            TrayMessages.PostMessageW(panelWindow, TrayMessages.Quit);
        DestroyWindow(window);
    }

    [UnmanagedCallersOnly]
    private static nint WindowProcedure(nint handle, uint message, nint wParam, nint lParam)
    {
        var host = current!;
        if (message == host.taskbarCreated && host.taskbarCreated != 0)
        {
            host.AddIcon();
            return 0;
        }
        switch (message)
        {
            case TrayCallback:
                switch ((uint)lParam & 0xFFFF)
                {
                    case WmLeftButtonUp:
                    case NinSelect:
                    case NinKeySelect:
                        host.OpenPanel();
                        break;
                    case WmContextMenu:
                        host.ShowMenu();
                        break;
                }
                return 0;
            case WmHotkey:
                switch ((int)wParam)
                {
                    case OpenId:
                        host.OpenPanel();
                        break;
                    case IncreaseId:
                        host.AdjustBrightness(Step);
                        break;
                    case DecreaseId:
                        host.AdjustBrightness(-Step);
                        break;
                }
                return 0;
            case TrayMessages.OpenPanel:
                host.OpenPanel();
                return 0;
            case TrayMessages.PanelReady:
                GetWindowThreadProcessId(wParam, out uint processId);
                if (host.panelProcess is { } starting && (uint)starting.Id == processId)
                {
                    host.panelWindow = wParam;
                    return 0;
                }
                return 1;
            case TrayMessages.PanelClosed:
                if (host.panelWindow == wParam)
                {
                    host.panelWindow = 0;
                    host.panelProcess?.Dispose();
                    host.panelProcess = null;
                }
                return 0;
            case TrayMessages.SetHotkeys:
                host.hotkeyError = host.ConfigureHotkeys(wParam != 0);
                return host.hotkeyError;
            case TrayMessages.GetHotkeyError:
                return host.hotkeyError;
            case TrayMessages.UpdateLanguage:
                host.english = Preferences.Load().IsEnglish;
                var updatedIcon = host.IconData();
                Shell_NotifyIconW(NimModify, ref updatedIcon);
                return 0;
            case TrayMessages.Quit:
            case WmClose:
                host.Quit();
                return 0;
            case WmDestroy:
                var icon = host.IconData();
                Shell_NotifyIconW(NimDelete, ref icon);
                PostQuitMessage(0);
                return 0;
            default:
                return DefWindowProcW(handle, message, wParam, lParam);
        }
    }
}
