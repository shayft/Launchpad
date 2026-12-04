using System.Text.Json;
using System.Text.Json.Serialization;

namespace PersonalApps;

/// <summary>The settings every app has. Kept in preferences.json in the app's data folder.</summary>
public sealed class Preferences
{
    /// <summary>"system", "light" or "dark".</summary>
    public string Theme { get; set; } = "system";

    /// <summary>"en" or "zh".</summary>
    public string Language { get; set; } = "en";

    /// <summary>One of Look.Hues. An app sets its own color as the default here.</summary>
    public string Color { get; set; } = "Blue";

    /// <summary>In a tool with a tray icon: the window's X hides the window and the tool keeps running.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Shortcuts the user changed, by name: "Launcher" to "Ctrl+Alt+Space". "" means none.</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = new();

    /// <summary>Where the main window was, in screen pixels. Null until it has been shown once.</summary>
    public int? WindowX { get; set; }

    public int? WindowY { get; set; }

    /// <summary>How big the main window was, in the design's units, so it survives a change of screen scale.</summary>
    public double? WindowWidth { get; set; }

    public double? WindowHeight { get; set; }

    public bool WindowMaximized { get; set; }

    private static string FilePath => Path.Combine(ThisApp.DataDir, "preferences.json");

    public static Preferences Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize(File.ReadAllText(FilePath), PreferencesJson.Default.Preferences) ?? new Preferences();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            ThisApp.Log($"preferences not read: {e.Message}");
        }
        return new Preferences();
    }

    public void Save()
    {
        try
        {
            SafeFile.Write(FilePath, JsonSerializer.Serialize(this, PreferencesJson.Default.Preferences));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ThisApp.Log($"preferences not saved: {e.Message}");
        }
    }
}

// Written out at build time, so it keeps working when the app is trimmed.
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Preferences))]
internal partial class PreferencesJson : JsonSerializerContext
{
}
