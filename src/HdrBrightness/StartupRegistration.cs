using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace HdrBrightness;

internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "HdrBrightnessQuicktool";

    internal static string LauncherPath => Path.Combine(AppContext.BaseDirectory, "HdrBrightness.exe");
    private static string Command => $"\"{LauncherPath}\" {TrayMessages.TrayArgument}";

    internal static bool TryRead(out bool enabled)
    {
        enabled = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            enabled = string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    internal static bool TrySet(bool enabled)
    {
        try
        {
            if (enabled)
            {
                string command = Command;
                if (!File.Exists(LauncherPath) || command.Length >= 260)
                    return false;

                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                key.SetValue(ValueName, command, RegistryValueKind.String);
            }
            else
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}
