using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace PersonalApps.Controls;

/// <summary>
/// SegmentedControl: two to four equal choices with a thumb that slides between them.
/// It answers on press, so nothing waits for the release. For five or more choices, use a ComboBox.
/// </summary>
public sealed partial class Segmented : UserControl
{
    private readonly List<Button> _buttons = new();
    private double _width = 76;
    private int _selected;

    /// <summary>Raised when the user picks a choice, with its index. Setting Selected from code doesn't raise it.</summary>
    public event Action<int>? SelectionChanged;

    /// <summary>The width of each choice. Widen it when a word doesn't fit.</summary>
    public double SegmentWidth
    {
        get => _width;
        set
        {
            _width = value;
            Thumb.Width = value;
            foreach (Button b in _buttons) b.Width = value;
            ThumbMove.X = _selected * value;
        }
    }

    public int Selected
    {
        get => _selected;
        set
        {
            if (value == _selected) return;
            _selected = value;
            SlideThumb.Stop();
            ThumbMove.X = value * _width;
            MarkSelected();
        }
    }

    public Segmented()
    {
        InitializeComponent();
        Thumb.Width = _width;
    }

    /// <summary>Sets the words. Call it again after the language changes; the choice stays.</summary>
    public void SetOptions(params string[] labels)
    {
        if (_buttons.Count != labels.Length)
        {
            Items.Children.Clear();
            _buttons.Clear();
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                Button button = new()
                {
                    Style = (Style)Application.Current.Resources["PaSegmentButton"],
                    Width = _width,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    ClickMode = ClickMode.Press,
                };
                button.Click += (_, _) => Select(index);
                _buttons.Add(button);
                Items.Children.Add(button);
            }
        }
        for (int i = 0; i < labels.Length; i++) _buttons[i].Content = labels[i];
        // Wide enough for the longest word, with 8 on each side: at Windows' larger text sizes a word
        // was cut off in 76 ("Wallpape", 150%, found in Launchpad on 2 Dec 2026).
        double need = Math.Ceiling(labels.Select(WordWidth).DefaultIfEmpty(0).Max() + 16);
        if (need > _width) SegmentWidth = need;
        MarkSelected();
    }

    /// <summary>How wide a word is drawn in a choice, at Windows' text size.</summary>
    private static double WordWidth(string word)
    {
        TextBlock probe = new() { Text = word, FontSize = 14 };
        probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    private void MarkSelected()
    {
        for (int i = 0; i < _buttons.Count; i++)
            _buttons[i].Style = (Style)Application.Current.Resources[i == _selected ? "PaSegmentButtonSelected" : "PaSegmentButton"];
    }

    private void Select(int index)
    {
        if (index == _selected) return;
        _selected = index;
        SlideTo.Value = index * _width;
        SlideThumb.Begin();
        MarkSelected();
        SelectionChanged?.Invoke(index);
    }
}
