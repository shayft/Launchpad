using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace PersonalApps.Controls;

/// <summary>
/// NavIcon: the design's icon, in the style of Windows' own Settings. A small full-color picture
/// with no tile behind it, the same in the light and dark themes. It goes beside a tab's name, at
/// the start of a list row, beside an app's name and at the top of an empty state.
///
/// Icon is a name from the design system's icons.json, such as "Settings" or "Home". Hue draws
/// it in another of the seven hues than its own; leave it empty as a rule.
/// The shapes are in NavIcons.cs, which tools/check.py writes from icons.json.
/// </summary>
public sealed partial class NavIcon : Canvas
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(NavIcon), new PropertyMetadata("", (d, _) => ((NavIcon)d).Draw()));

    public static readonly DependencyProperty HueProperty = DependencyProperty.Register(
        nameof(Hue), typeof(string), typeof(NavIcon), new PropertyMetadata("", (d, _) => ((NavIcon)d).Draw()));

    /// <summary>24 on a tab, 28 at the start of a row, 40 beside an app's name or in an empty state.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(NavIcon), new PropertyMetadata(24.0, (d, _) => ((NavIcon)d).Resize()));

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    // The shapes are drawn on a 24 by 24 grid, and the whole grid is scaled to the size asked for.
    private void Resize()
    {
        Width = Height = Size;
        RenderTransform = Size == 24 ? null : new ScaleTransform { ScaleX = Size / 24, ScaleY = Size / 24 };
    }

    public NavIcon()
    {
        Width = 24;
        Height = 24;
        VerticalAlignment = VerticalAlignment.Center;
        // It sits beside the tab's name, so a screen reader has nothing to gain from it.
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
    }

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Hue
    {
        get => (string)GetValue(HueProperty);
        set => SetValue(HueProperty, value);
    }

    private void Draw()
    {
        Children.Clear();
        if (!NavIcons.All.TryGetValue(Icon, out (string Hue, NavIcons.Shape[] Shapes) icon))
        {
            // Nothing is drawn, which is easy to miss, so it is written down.
            if (Icon.Length > 0) ThisApp.Log($"NavIcon: icons.json has no icon named {Icon}");
            return;
        }
        string hue = Hue.Length > 0 ? Hue : icon.Hue;
        // Both of the hue's values, whatever the theme: its light-theme value is the deep tone
        // and its dark-theme value the light one.
        Color deep = Look.Value("Pa" + hue, dark: false);
        Color light = Look.Value("Pa" + hue, dark: true);
        Color white = Look.Value("PaOn" + hue, dark: false);

        foreach (NavIcons.Shape shape in icon.Shapes)
        {
            Brush brush = shape.Tone switch
            {
                'm' => Fade(light, deep),
                'd' => new SolidColorBrush(deep),
                'l' => new SolidColorBrush(light),
                _ => new SolidColorBrush(white),
            };
            Microsoft.UI.Xaml.Shapes.Path path = new()
            {
                Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), shape.Data),
                Opacity = shape.Opacity,
            };
            if (shape.Stroke > 0)
            {
                path.Stroke = brush;
                path.StrokeThickness = shape.Stroke;
                path.StrokeStartLineCap = path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
            }
            else path.Fill = brush;
            Children.Add(path);
        }
    }

    /// <summary>Light at the top left to deep at the bottom right, across the whole icon and not each shape.</summary>
    private static LinearGradientBrush Fade(Color light, Color deep)
    {
        double[] f = NavIcons.Fade;
        LinearGradientBrush brush = new()
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(f[0], f[1]),
            EndPoint = new Point(f[2], f[3]),
        };
        brush.GradientStops.Add(new GradientStop { Color = light, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = deep, Offset = 1 });
        return brush;
    }
}
