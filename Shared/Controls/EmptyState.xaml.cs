using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PersonalApps.Controls;

/// <summary>
/// EmptyState: what a screen shows when it has nothing to list. An icon, a short title, one line,
/// and at most one button. Center it in the space the list would fill.
///   Nothing yet: the icon of the thing that is missing, and a line saying how to begin.
///   No results:  Icon "Search", with a button that undoes the filter.
///   Couldn't load: Icon "Warning", with a button to try again. Say what failed in plain words.
/// </summary>
public sealed partial class EmptyState : UserControl
{
    public event Action? ButtonClick;

    /// <summary>A NavIcon by name: the thing that is missing, "Search" for no results, "Warning" for a failure.</summary>
    public string Icon
    {
        get => Picture.Icon;
        set => Picture.Icon = value;
    }

    public string Title
    {
        get => TitleText.Text;
        set => TitleText.Text = value;
    }

    public string Line
    {
        get => LineText.Text;
        set => LineText.Text = value;
    }

    /// <summary>Empty for no button.</summary>
    public string ButtonText
    {
        get => ActionButton.Content as string ?? "";
        set
        {
            ActionButton.Content = value;
            ActionButton.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public EmptyState()
    {
        InitializeComponent();
        ActionButton.Click += (_, _) => ButtonClick?.Invoke();
        Motion.AddPressScale(ActionButton);
        Loaded += (_, _) =>
        {
            Strings.Changed += Weigh;
            Weigh();
        };
        Unloaded += (_, _) => Strings.Changed -= Weigh;
    }

    private void Weigh() => Strings.Headings(TitleText);
}
