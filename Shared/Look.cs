using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace PersonalApps;

/// <summary>The window's theme and the app's color, and the design's colors for code that needs them.</summary>
public static class Look
{
    public static readonly string[] Hues = { "Blue", "Purple", "Pink", "Orange", "Green", "Teal", "Graphite" };

    private static ResourceDictionary? _light, _dark;
    private static Window? _window;
    private static FrameworkElement? _root;

    /// <summary>The app's color: one of Hues.</summary>
    public static string Hue { get; private set; } = "Blue";

    /// <summary>The theme chosen in Settings. Default means follow Windows.</summary>
    public static ElementTheme Theme { get; private set; } = ElementTheme.Default;

    public static event Action? ColorChanged;

    /// <summary>Gives another window's content the same theme as the main window. Call it each time that window opens.</summary>
    public static void ApplyTo(FrameworkElement root)
    {
        // Set twice on purpose: controls only re-read the app's color when the theme changes.
        root.RequestedTheme = Theme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        root.RequestedTheme = Theme;
    }

    /// <summary>Call once the window exists, with the element at the top of its content.</summary>
    public static void Attach(Window window, FrameworkElement root)
    {
        _window = window;
        _root = root;
    }

    /// <summary>
    /// A color from Theme.xaml for the theme this element is in. Use this from code.
    /// Application.Current.Resources["..."] gives the system theme's color even when the window is set
    /// to the other theme, which once gave white text on white.
    /// </summary>
    public static SolidColorBrush Brush(FrameworkElement where, string key) =>
        (SolidColorBrush)Colors(where.ActualTheme == ElementTheme.Dark)[key];

    public static Color Value(string key, bool dark) => ((SolidColorBrush)Colors(dark)[key]).Color;

    /// <summary>"system" follows Windows live. "light" and "dark" hold the window to one theme.</summary>
    public static void SetTheme(string theme)
    {
        ElementTheme wanted = theme switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        Theme = wanted;
        if (_root == null || _window == null) return;
        _root.RequestedTheme = wanted;
        _window.AppWindow.TitleBar.PreferredTheme = wanted switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    /// <summary>
    /// Makes one of the seven hues the app's color. Native controls take it from Windows' accent
    /// resources: the light theme reads the darker steps and the dark theme the lighter ones.
    /// </summary>
    public static void SetColor(string hue)
    {
        if (Array.IndexOf(Hues, hue) < 0) hue = "Blue";
        Hue = hue;
        Color light = Value("Pa" + hue, false), dark = Value("Pa" + hue, true);
        ResourceDictionary resources = Application.Current.Resources;
        foreach (string key in new[] { "SystemAccentColor", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3" })
            resources[key] = light;
        foreach (string key in new[] { "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3" })
            resources[key] = dark;

        // Controls already on screen only re-read the color when the theme changes, so flip it and flip it back.
        if (_root != null)
        {
            ElementTheme current = _root.RequestedTheme;
            _root.RequestedTheme = _root.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
            _root.RequestedTheme = current;
        }
        ColorChanged?.Invoke();
    }

    private static ResourceDictionary Colors(bool dark)
    {
        if (_light == null)
        {
            foreach (ResourceDictionary merged in Application.Current.Resources.MergedDictionaries)
            {
                if (merged.ThemeDictionaries.TryGetValue("Light", out object? light) && light is ResourceDictionary found && found.ContainsKey("PaBlue"))
                {
                    _light = found;
                    _dark = (ResourceDictionary)merged.ThemeDictionaries["Dark"];
                    break;
                }
            }
            if (_light == null) throw new InvalidOperationException("Shared/Theme.xaml isn't merged in App.xaml.");
        }
        return dark ? _dark! : _light;
    }
}
