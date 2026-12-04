using System.Text.Json;
using Microsoft.Win32;
using PersonalApps;

namespace Launchpad.Model;

/// <summary>
/// The finished macOS-style icons Gu chose in the icon review (21 Nov 2026), drawn by
/// <c>tools/icons/make_icons.py</c> into <c>Assets/AppIcons</c>: a light and a dark picture for each of
/// those apps, found by the app's ID in <c>map.json</c>. In the plate style they take the plate's place,
/// unless the icon editor changed that app; the plain style keeps every app's own icon.
/// </summary>
public static class AppIcons
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcons");
    private static Dictionary<string, (string Light, string Dark)>? _map;

    /// <summary>True while the dark pictures show.</summary>
    public static bool Dark { get; private set; }

    /// <summary>Part of what tells a tile to draw again: changes when the pictures switch theme.</summary>
    public static string Key => Dark ? "dark" : "light";

    /// <summary>The app's finished picture in the current theme, or null when it has none.</summary>
    public static string? File(string id) =>
        Map().TryGetValue(id, out (string Light, string Dark) pair) ? Path.Combine(Folder, Dark ? pair.Dark : pair.Light) : null;

    /// <summary>
    /// Takes the theme from Launchpad's own setting, or from Windows' app theme when it is "system", as
    /// the Settings window does. True when the pictures switched.
    /// </summary>
    public static bool Follow(string theme)
    {
        bool dark = theme switch { "dark" => true, "light" => false, _ => !AppsAreLight() };
        if (dark == Dark) return false;
        Dark = dark;
        return true;
    }

    private static bool AppsAreLight()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
    }

    /// <summary>map.json: each app's ID with its light and dark file name (the same name when one picture serves both).</summary>
    private static Dictionary<string, (string Light, string Dark)> Map()
    {
        if (_map != null) return _map;
        _map = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        // The public copy has none of them (2 Dec 2026, Gu: plates for every app there): no map, nothing to log.
        string file = Path.Combine(Folder, "map.json");
        if (!System.IO.File.Exists(file)) return _map;
        try
        {
            // Read as a document rather than through the serializer, which trimming would need told about.
            using JsonDocument doc = JsonDocument.Parse(System.IO.File.ReadAllText(file));
            foreach (JsonProperty app in doc.RootElement.EnumerateObject())
            {
                if (app.Value.ValueKind != JsonValueKind.Array || app.Value.GetArrayLength() != 2) continue;
                if (app.Value[0].GetString() is { Length: > 0 } light && app.Value[1].GetString() is { Length: > 0 } dark)
                    _map[app.Name] = (light, dark);
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            ThisApp.Log($"app icons: {e.Message}");
        }
        return _map;
    }
}
