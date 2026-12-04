using Launchpad.Pages;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PersonalApps;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace Launchpad;

/// <summary>
/// Launchpad's Settings window. It is made the first time it is wanted. Its X only hides it:
/// Launchpad keeps running in the background, and Quit in the tray menu ends it.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly Preferences _preferences;
    private readonly WindowPlace? _place;
    private bool _quitting;
    private bool _shown;

    public MainWindow(Preferences preferences)
    {
        _preferences = preferences;
        InitializeComponent();

        // Its own taskbar button: with Launchpad's ID, a click on the pinned icon would switch to Settings instead of opening the Launchpad.
        Model.Setup.SetWindowId(WinRT.Interop.WindowNative.GetWindowHandle(this), Model.Setup.SettingsId);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        if (ThisApp.IsTestRun)
        {
            double testScale = Floating.Scale(this);
            (int width, int height) = ThisApp.TestSize ?? (1040, 760);
            AppWindow.Resize(new SizeInt32((int)(width * testScale), (int)(height * testScale)));
        }
        else _place = WindowPlace.Restore(this, preferences, 1040, 760);
        double scale = Floating.Scale(this);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(720 * scale);
            presenter.PreferredMinimumHeight = (int)(480 * scale);
        }

        Look.Attach(this, Root);
        Look.SetTheme(preferences.Theme);
        Strings.Changed += ApplyLanguage;
        ApplyLanguage();

        AppWindow.Closing += (sender, args) =>
        {
            _preferences.Save();
            if (_quitting) return;
            args.Cancel = true;
            sender.Hide();
        };
        Closed += (_, _) => _preferences.Save();
    }

    /// <summary>Brings the window forward on one of its pages: General, Appearance, Search, HiddenItems or Storage. Any other name (Shortcuts, Advanced and About were pages once) opens General.</summary>
    public void OpenPage(string? tag)
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        if (!_shown)
        {
            _shown = true;
            _place?.Shown();
        }
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (tag != null || Nav.SelectedItem == null)
        {
            void Select() => Nav.SelectedItem = ItemFor(tag ?? "General") ?? Nav.MenuItems[0];
            // Selected from code after loading: IsSelected="True" in XAML crashes at startup.
            if (Root.IsLoaded) Select();
            else Root.Loaded += (_, _) => Select();
        }
    }

    public void Quit()
    {
        _quitting = true;
        Close();
    }

    public void ShowToast(string message, string? actionLabel = null, Action? action = null) => Toast.Show(message, actionLabel, action);

    private NavigationViewItem? ItemFor(string tag) =>
        Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => (string)item.Tag == tag);

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args) => ShowPage();

    private void ShowPage()
    {
        string tag = (Nav.SelectedItem as NavigationViewItem)?.Tag as string ?? "General";
        SettingsPage page = new(tag, this);
        PageHost.Children.Clear();
        PageHost.Children.Add(page);
        Motion.Arrive(page.Sections);
    }

    /// <summary>Shows the page again, after a change that alters what it lists.</summary>
    public void RefreshPage()
    {
        if (PageHost.Children.FirstOrDefault() is SettingsPage current)
        {
            SettingsPage page = new(current.Page, this);
            PageHost.Children.Clear();
            PageHost.Children.Add(page);
        }
    }

    private void ApplyLanguage()
    {
        AppTitleBar.Title = Strings.Get("LaunchpadSettings");
        Title = AppTitleBar.Title;
        foreach (NavigationViewItem item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            string word = Strings.Get((string)item.Tag);
            if (item.Content is StackPanel { Children.Count: 2 } panel && panel.Children[1] is TextBlock text) text.Text = word;
            AutomationProperties.SetName(item, word);
        }
        RefreshPage();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);
}
