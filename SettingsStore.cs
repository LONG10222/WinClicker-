using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinClicker;

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "WinClicker",
        "settings.json");

    public static ClickerSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return new ClickerSettings();
            }

            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<ClickerSettings>(json, SerializerOptions);
            return settings is null || settings.Actions.Count == 0 ? new ClickerSettings() : settings;
        }
        catch
        {
            return new ClickerSettings();
        }
    }

    public static void Save(ClickerSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var json = JsonSerializer.Serialize(settings, SerializerOptions);
        File.WriteAllText(SettingsPath, json);
    }
}
