using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;

namespace PersonalApps;

/// <summary>
/// Start with Windows, through the current user's Run list. Turning it off removes the entry.
/// The entry carries ThisApp.StartupOption, so the app knows when it was Windows that started it.
/// </summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string Exe => $"\"{Environment.ProcessPath}\"";

    private static string Command => $"{Exe} {ThisApp.StartupOption}";

    public static bool IsOn
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ThisApp.Name) is string command && command.StartsWith(Exe, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(ThisApp.Name, Command);
        else key.DeleteValue(ThisApp.Name, false);
    }

    /// <summary>
    /// Call once when the app starts. Brings the entry up to date: one written by an older build has no
    /// startup option, and one written before the app's folder was moved points at the old place, so the
    /// app didn't start with Windows and Settings showed the switch off. Only an entry that starts a
    /// program with this app's file name is rewritten; a copy with a data folder of its own (a trial)
    /// leaves it alone.
    /// </summary>
    public static void Refresh()
    {
        if (ThisApp.HasOwnDataFolder) return;
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(ThisApp.Name) is not string command || command == Command) return;
        if (!Path.GetFileName(ProgramOf(command)).Equals(Path.GetFileName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase)) return;
        Set(true);
    }

    /// <summary>The program a command line starts: the part in quotes, or up to the first space.</summary>
    private static string ProgramOf(string command)
    {
        if (!command.StartsWith('"')) return command.Split(' ')[0];
        int end = command.IndexOf('"', 1);
        return end > 1 ? command[1..end] : "";
    }
}
/// <summary>The design's Dialog: a short question before something that can't be undone.</summary>
public static class Dialogs
{
    private static bool _open;

    /// <summary>
    /// True when the action was chosen. Cancel comes first and the action last. Name the action
    /// ("Clear"), never "OK". A destructive action gets the danger button.
    /// </summary>
    public static async Task<bool> Confirm(FrameworkElement owner, string title, string body, string action, bool destructive) =>
        (await Ask(owner, title, body, action, destructive, null)).Chosen;

    /// <summary>
    /// The same, with one switch under the line for a choice that goes with the action, off at first
    /// ("Delete layout and settings too"). Returns whether the action was chosen and whether the switch was on.
    /// </summary>
    public static Task<(bool Chosen, bool On)> ConfirmWithSwitch(FrameworkElement owner, string title, string body, string action, bool destructive, string switchLabel) =>
        Ask(owner, title, body, action, destructive, switchLabel);

    private static async Task<(bool Chosen, bool On)> Ask(FrameworkElement owner, string title, string body, string action, bool destructive, string? switchLabel)
    {
        // Showing a second dialog while one is open throws.
        if (_open) return (false, false);
        _open = true;
        try
        {
            TextBlock line = new() { Text = body, Style = (Style)Application.Current.Resources["PaDialogText"] };
            ToggleSwitch? toggle = null;
            FrameworkElement content = line;
            if (switchLabel != null)
            {
                // The switch's own words sit at its left, as in a settings row; the switch itself at the right.
                toggle = new ToggleSwitch { Style = (Style)Application.Current.Resources["PaToggle"], IsOn = false, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(toggle, switchLabel);
                Grid row = new() { Margin = new Thickness(0, 16, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = switchLabel, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(toggle, 1);
                row.Children.Add(toggle);
                StackPanel both = new();
                both.Children.Add(line);
                both.Children.Add(row);
                content = both;
            }
            ContentDialog dialog = new()
            {
                XamlRoot = owner.XamlRoot,
                // A dialog doesn't take the window's theme by itself.
                RequestedTheme = owner.ActualTheme,
                Title = title,
                Content = content,
                PrimaryButtonText = Strings.Get("Cancel"),
                SecondaryButtonText = action,
                SecondaryButtonStyle = (Style)Application.Current.Resources[destructive ? "PaDangerButton" : "AccentButtonStyle"],
                DefaultButton = ContentDialogButton.None,
            };
            bool chosen = await dialog.ShowAsync() == ContentDialogResult.Secondary;
            return (chosen, chosen && toggle?.IsOn == true);
        }
        finally
        {
            _open = false;
        }
    }
}

public static class Popups
{
    /// <summary>
    /// A ComboBox opens its list in a separate window, which shows the busy cursor until the mouse
    /// moves. This draws the list inside the app window. Call it for every ComboBox.
    /// Also: never refill a ComboBox while its list is open or closing. That quits the app.
    /// </summary>
    public static void KeepInWindow(ComboBox box)
    {
        if (box.IsLoaded) Constrain(box);
        else box.Loaded += (_, _) => Constrain(box);
    }

    private static void Constrain(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is Popup popup) popup.ShouldConstrainToRootBounds = true;
            Constrain(child);
        }
    }
}

public static class PageWidth
{
    /// <summary>
    /// Keeps a page's content at most <paramref name="max"/> wide and never wider than its part of
    /// the window. Give the content HorizontalAlignment="Center", so that in a wide or maximized
    /// window it sits in the middle of that part instead of against its left edge.
    /// With horizontal scrolling left on, a ScrollViewer pushes content past the window's edge;
    /// PaPageScroll turns that off and this sets the width.
    /// </summary>
    public static void Fit(ScrollViewer scroll, FrameworkElement content, double max = 760)
    {
        scroll.SizeChanged += (_, e) => content.Width = Math.Min(max, e.NewSize.Width);
    }
}
