using System;
using System.IO;
using System.Text.Json;

namespace HdrBrightness;

internal sealed record Preferences(bool HotkeysEnabled = false, string? MonitorDevicePath = null)
{
    private static readonly string PathToFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HdrBrightnessQuicktool", "settings.json");

    public static Preferences Load()
    {
        try
        {
            return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PathToFile)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public bool TrySave()
    {
        string temporary = PathToFile + "." + Environment.ProcessId + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathToFile)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, PathToFile, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
