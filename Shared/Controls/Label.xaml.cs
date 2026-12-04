using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PersonalApps.Controls;

/// <summary>
/// Label: a small rounded tag that states one fact about a row, in a word. It never looks clickable.
/// A status kind always shows an icon too, so color is never the only signal. At most two in a row.
/// </summary>
public sealed partial class Label : UserControl
{
    private string _kind = "Plain";

    public string Text
    {
        get => Word.Text;
        set => Word.Text = value;
    }

    /// <summary>Plain, Success, Warning or Danger.</summary>
    public string Kind
    {
        get => _kind;
        set
        {
            _kind = value;
            Apply();
        }
    }

    public Label()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => Apply();
        Loaded += (_, _) => Apply();
    }

    private void Apply()
    {
        (string color, string glyph) = _kind switch
        {
            "Success" => ("PaSuccess", ""),
            "Warning" => ("PaWarning", ""),
            "Danger" => ("PaDanger", ""),
            _ => ("PaInkMuted", ""),
        };
        Word.Foreground = Icon.Foreground = Look.Brush(this, color);
        Icon.Glyph = glyph;
        Icon.Visibility = glyph.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
