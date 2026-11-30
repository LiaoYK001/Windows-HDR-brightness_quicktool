using System;
using System.Runtime.InteropServices;

namespace HdrBrightness;

internal static class TrayMessages
{
    internal const string WindowClass = "WindowsHdrBrightnessQuicktool.Tray";
    internal const string TrayArgument = "--tray";
    internal const string PanelArgument = "--panel";

    internal const uint OpenPanel = 0x8001;
    internal const uint PanelReady = 0x8002;
    internal const uint PanelClosed = 0x8003;
    internal const uint SetHotkeys = 0x8004;
    internal const uint GetHotkeyError = 0x8005;
    internal const uint UpdateLanguage = 0x8006;
    internal const uint Quit = 0x8007;
    internal const uint AdjustBrightness = 0x8008;

    internal static nint FindHost() => FindWindowW(WindowClass, null);

    internal static int Send(nint window, uint message, nint value = 0)
    {
        const uint AbortIfHung = 0x0002;
        return SendMessageTimeoutW(window, message, value, 0, AbortIfHung, 2000, out nint result) == 0
            ? 1460
            : (int)result;
    }

    internal static string Title(bool english) => english ? "HDR Brightness Quicktool" : "HDR 亮度快捷工具";
    internal static string ExitLabel(bool english) => english ? "Exit" : "退出";

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string className, string? windowName);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern bool PostMessageW(nint window, uint message, nint wParam = 0, nint lParam = 0);

    [DllImport("user32.dll", ExactSpelling = true)]
    internal static extern bool AllowSetForegroundWindow(uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageTimeoutW(nint window, uint message, nint wParam, nint lParam,
        uint flags, uint timeout, out nint result);
}
