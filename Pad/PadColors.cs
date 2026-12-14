using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Launchpad.Pad;

/// <summary>
/// The Launchpad's own colors: white names on the blurred wallpaper, white glass for highlights, a grey
/// folder panel. In Windows' high contrast they become Windows' own system colors instead (2 Dec 2026, Gu;
/// the design system does the same for Settings): the window's color for the background (no wallpaper),
/// its text color for names, lines and dots, and the highlight for what is hovered or chosen. Read once
/// at start; a change of high contrast starts Launchpad again (see PadWindow.Answer), as it is rare
/// and every color would otherwise have to be set again.
/// </summary>
internal static class PadColors
{
    private static readonly UISettings Ui = new();

    /// <summary>Windows' high contrast was on when Launchpad started.</summary>
    public static readonly bool High = HighNow();

    /// <summary>High contrast is on or off now, not as it was at start: Launchpad starts again when they differ.</summary>
    public static bool Changed => HighNow() != High;

    /// <summary>
    /// Asked of Windows directly. WinRT's AccessibilitySettings told the state, but subscribing to its change
    /// event failed in this desktop app (2 Dec 2026), so a change is heard as the window message Windows sends
    /// every window (see PadWindow.Answer).
    /// </summary>
    private static bool HighNow()
    {
        HighContrast hc = new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<HighContrast>() };
        return SystemParametersInfo(0x42, (uint)hc.Size, ref hc, 0) && (hc.Flags & 1) != 0;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct HighContrast
    {
        public int Size, Flags;
        public nint Scheme;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(uint action, uint size, ref HighContrast value, uint flags);

    private static Color Sys(UIElementType type) => Ui.UIElementColor(type);

    private static Color White(double alpha) => Color.FromArgb((byte)(alpha * 255), 255, 255, 255);

    private static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B);

    /// <summary>Names, words and dots.</summary>
    public static Color Text => High ? Sys(UIElementType.WindowText) : Color.FromArgb(255, 255, 255, 255);

    /// <summary>Folder names under a result, a row's folder and kind, "No results".</summary>
    public static Color Muted => High ? Sys(UIElementType.WindowText) : Color.FromArgb(255, 0xD6, 0xD6, 0xD6);

    /// <summary>The background: the window's color in high contrast (otherwise the wallpaper shows).</summary>
    public static Color Back => Sys(UIElementType.Window);

    /// <summary>Under the pointer.</summary>
    public static Color Hover => High ? WithAlpha(Sys(UIElementType.Highlight), 0.35) : White(0.10);

    /// <summary>The item chosen with the keyboard, and a result row.</summary>
    public static Color Selected => High ? WithAlpha(Sys(UIElementType.Highlight), 0.55) : White(0.14);

    /// <summary>A field's or panel's fill: the search field, This PC's box.</summary>
    public static Color Field(double alpha) => High ? Sys(UIElementType.Window) : White(alpha);

    /// <summary>A field's or panel's edge.</summary>
    public static Color Line(double alpha) => High ? Sys(UIElementType.WindowText) : White(alpha);

    /// <summary>An open folder's panel.</summary>
    public static Color Panel => High ? Sys(UIElementType.Window) : Color.FromArgb(170, 140, 140, 145);

    /// <summary>The dot before a new app's name.</summary>
    public static Color NewDot => High ? Sys(UIElementType.Highlight) : Color.FromArgb(255, 0x0A, 0x84, 0xFF);

    /// <summary>Inside the outline of a name being changed: faint, so the text cursor shows (see PadWindow.BeginRename).</summary>
    public static Color NameFill => High ? Sys(UIElementType.Window) : Color.FromArgb(64, 0, 0, 0);

    /// <summary>Selected letters in a text box: a clear blue, white letters on it at about 5:1; Windows' own in high contrast.</summary>
    public static Color TextSelection => High ? Sys(UIElementType.Highlight) : Color.FromArgb(255, 0x2F, 0x6F, 0xD6);
}

/// <summary>
/// The brushes the Launchpad's tiles, pages, dots and PC folder panel share, one of each rather than one per element or
/// per hover. Made on the window's thread when first needed, so touch them nowhere else.
/// </summary>
internal static class PadBrushes
{
    /// <summary>See-through, but it takes clicks.</summary>
    public static readonly SolidColorBrush Clear = new(Microsoft.UI.Colors.Transparent);
    public static readonly SolidColorBrush Text = new(PadColors.Text), Muted = new(PadColors.Muted), Selected = new(PadColors.Selected), NewDot = new(PadColors.NewDot);
    /// <summary>Under the pointer; and the outline of the row the keys are on in a PC folder's list.</summary>
    public static readonly SolidColorBrush Hover = new(PadColors.Hover), Outline = new(PadColors.Line(0.35));
    /// <summary>A folder's icon, and the plate behind an icon about to become one; an icon not built yet.</summary>
    public static readonly SolidColorBrush Frost = new(Plates.White(0.5)), Empty = new(Plates.White(0.16));
}
