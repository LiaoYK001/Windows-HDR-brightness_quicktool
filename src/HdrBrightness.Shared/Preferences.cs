using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HdrBrightness;

internal sealed record Preferences(bool HotkeysEnabled = false, string? MonitorDevicePath = null, string? Language = null)
{
    private static readonly string PathToFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HdrBrightnessQuicktool", "settings.json");

    [JsonIgnore]
    public bool IsEnglish => Language == "en";

    public static Preferences Load()
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(PathToFile), PreferencesJson.Default.Preferences) ?? new();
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
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, PreferencesJson.Default.Preferences));
            File.Move(temporary, PathToFile, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

[JsonSerializable(typeof(Preferences))]
internal sealed partial class PreferencesJson : JsonSerializerContext;
