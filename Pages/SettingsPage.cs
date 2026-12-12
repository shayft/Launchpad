using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PersonalApps;
using PersonalApps.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Launchpad.Pages;

/// <summary>
/// One page of Launchpad's settings, built from the design's rows: every row the same height,
/// every change applied at once, no Save button.
/// </summary>
public sealed partial class SettingsPage : UserControl
{
    private static readonly string[] Themes = { "system", "light", "dark" };
    private static readonly string[] Grids = { "roomy", "standard", "dense" };

    private readonly StackPanel _body = new() { Padding = new Thickness(32, 4, 32, 32), HorizontalAlignment = HorizontalAlignment.Center, Spacing = 20 };
    private readonly MainWindow _window;

    public string Page { get; }

    public IEnumerable<UIElement> Sections => _body.Children.Skip(1);

    public SettingsPage(string page, MainWindow window)
    {
        Page = page;
        _window = window;
        ScrollViewer scroll = new() { Style = Res<Style>("PaPageScroll"), Content = _body };
        PageWidth.Fit(scroll, _body);
        Content = scroll;
        TextBlock title = new() { Text = Strings.Get(page), Style = Res<Style>("PaTitle") };
        Strings.Headings(title);
        _body.Children.Add(title);
        switch (page)
        {
            case "Appearance": BuildAppearance(); break;
            case "Search": BuildSearch(); break;
            case "HiddenItems": BuildHidden(); break;
            case "Storage": BuildStorage(); break;
            default: BuildGeneral(); break;
        }
    }

    private static T Res<T>(string key) => (T)Application.Current.Resources[key];

    private static Grid Row(string label, string? caption, FrameworkElement? control)
    {
        Grid row = new() { Style = Res<Style>("PaRow") };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
        if (caption != null) text.Children.Add(new TextBlock { Text = caption, Style = Res<Style>("PaCaption"), TextWrapping = TextWrapping.Wrap });
        row.Children.Add(text);
        if (control != null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            AutomationProperties.SetName(control, label);
        }
        return row;
    }

    private void Group(string? head, params FrameworkElement[] rows)
    {
        StackPanel group = new();
        if (head != null)
        {
            TextBlock h = new() { Text = head, Style = Res<Style>("PaGroupHead") };
            Strings.Headings(h);
            group.Children.Add(h);
        }
        StackPanel inside = new();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) inside.Children.Add(new Border { Style = Res<Style>("PaDivider") });
            inside.Children.Add(rows[i]);
        }
        group.Children.Add(new Border { Style = Res<Style>("PaGroup"), Child = inside });
        _body.Children.Add(group);
    }

    private static Segmented Choice(int selected, Action<int> changed, params string[] words)
    {
        Segmented choice = new();
        choice.SetOptions(words.Select(Strings.Get).ToArray());
        choice.Selected = Math.Max(0, selected);
        choice.SelectionChanged += changed;
        return choice;
    }

    private static ToggleSwitch Switch(bool on, Action<bool> changed)
    {
        ToggleSwitch toggle = new() { Style = Res<Style>("PaToggle"), IsOn = on };
        toggle.Toggled += (_, _) => changed(toggle.IsOn);
        return toggle;
    }

    /// <summary>A small button showing only an icon, with its word as the tooltip and for screen readers.</summary>
    private static Button IconButton(string glyph, string word, Action run)
    {
        Button button = new() { Style = Res<Style>("PaIconButton"), Content = new FontIcon { Glyph = glyph, FontSize = 16 } };
        ToolTipService.SetToolTip(button, Strings.Get(word));
        AutomationProperties.SetName(button, Strings.Get(word));
        button.Click += (_, _) => run();
        return button;
    }

    private static Button ActionButton(string word, Action run, bool danger = false)
    {
        Button button = new() { Content = Strings.Get(word) };
        if (danger) button.Style = Res<Style>("PaDangerButton");
        button.Click += (_, _) => run();
        Motion.AddPressScale(button);
        return button;
    }

    /// <summary>
    /// General, then what were the Shortcuts, Advanced and About pages, each under its own name and in
    /// the order the pages had.
    /// </summary>
    private void BuildGeneral()
    {
        Preferences prefs = App.Preferences;
        Segmented theme = Choice(Array.IndexOf(Themes, prefs.Theme), i =>
        {
            prefs.Theme = Themes[i];
            Look.SetTheme(prefs.Theme);
            prefs.Save();
        }, "System", "Light", "Dark");
        Segmented language = new();
        language.SetOptions("English", "中文");
        language.Selected = prefs.Language == "zh" ? 1 : 0;
        language.SelectionChanged += i =>
        {
            prefs.Language = i == 1 ? "zh" : "en";
            prefs.Save();
            // Later, so the control isn't rebuilt while it is still handling its own click.
            DispatcherQueue.Post(() => Strings.SetLanguage(i == 1));
        };
        Group(null,
            Row(Strings.Get("Theme"), Strings.Get("ThemeNote"), theme),
            Row(Strings.Get("Language"), null, language),
            Row(Strings.Get("StartWithWindows"), null, Switch(Startup.IsOn, Startup.Set)),
            Row(Strings.Get("ShowTrayIcon"), null, Switch(App.Settings.TrayIcon, App.SetTrayIcon)),
            Row(Strings.Get("ExplorerMenu"), Strings.Get("ExplorerMenuNote"), Switch(App.Settings.ExplorerMenu, App.SetExplorerMenu)));
        BuildShortcuts();
        BuildAdvanced();
        BuildAbout();
    }

    private void BuildShortcuts()
    {
        ShortcutField keys = new() { Keys = App.OpenKeys, TryChange = App.ChangeOpenKeys };
        TextBlock problem = new() { Style = Res<Style>("PaError"), Visibility = App.OpenShortcutWorks || App.OpenKeys.Length == 0 ? Visibility.Collapsed : Visibility.Visible, Text = Strings.Get("AlreadyInUse") };
        // A function key alone (F4) is allowed, but then no other app gets that key.
        static bool Lone(string k) => k.Length > 0 && !k.Contains('+');
        TextBlock lone = new() { Style = Res<Style>("PaCaption"), TextWrapping = TextWrapping.Wrap, Text = Strings.Get("LoneKeyNote"), Visibility = Lone(App.OpenKeys) ? Visibility.Visible : Visibility.Collapsed };
        keys.RecordingChanged += App.PauseShortcuts;
        keys.Changed += k => lone.Visibility = Lone(k) ? Visibility.Visible : Visibility.Collapsed;
        keys.Problem += word =>
        {
            problem.Text = word == null ? "" : Strings.Get(word);
            problem.Visibility = word == null ? Visibility.Collapsed : Visibility.Visible;
        };
        Grid row = Row(Strings.Get("OpenLaunchpad"), null, keys);
        ((StackPanel)row.Children[0]).Children.Add(lone);
        ((StackPanel)row.Children[0]).Children.Add(problem);

        // The search bar: none of its own unless set, as Left Alt twice opens it.
        ShortcutField barKeys = new() { Keys = App.BarKeys, TryChange = App.ChangeBarKeys };
        TextBlock barProblem = new() { Style = Res<Style>("PaError"), Visibility = App.BarShortcutWorks || App.BarKeys.Length == 0 ? Visibility.Collapsed : Visibility.Visible, Text = Strings.Get("AlreadyInUse") };
        TextBlock barLone = new() { Style = Res<Style>("PaCaption"), TextWrapping = TextWrapping.Wrap, Text = Strings.Get("LoneKeyNote"), Visibility = Lone(App.BarKeys) ? Visibility.Visible : Visibility.Collapsed };
        barKeys.RecordingChanged += App.PauseShortcuts;
        barKeys.Changed += k => barLone.Visibility = Lone(k) ? Visibility.Visible : Visibility.Collapsed;
        barKeys.Problem += word =>
        {
            barProblem.Text = word == null ? "" : Strings.Get(word);
            barProblem.Visibility = word == null ? Visibility.Collapsed : Visibility.Visible;
        };
        Grid barRow = Row(Strings.Get("OpenSearchBar"), null, barKeys);
        ((StackPanel)barRow.Children[0]).Children.Add(barLone);
        ((StackPanel)barRow.Children[0]).Children.Add(barProblem);
        // Over admin windows: Windows' admin prompt each way; refused, the switch goes back.
        ToggleSwitch admin = Switch(App.Settings.AdminWindows, _ => { });
        bool reverting = false;
        admin.Toggled += async (_, _) =>
        {
            if (reverting) return;
            bool wanted = admin.IsOn;
            admin.IsEnabled = false;
            bool done = await App.SetAdminWindowsAsync(wanted);
            admin.IsEnabled = true;
            if (done) return;
            reverting = true;
            admin.IsOn = !wanted;
            reverting = false;
        };
        // The helper's copy in Program Files is older than the one beside Launchpad: one admin prompt makes it the same.
        StackPanel adminControls = new() { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        if (App.Settings.AdminWindows && KeysHelper.NeedsUpdate())
        {
            Button? update = null;
            update = ActionButton("Update", async () =>
            {
                update!.IsEnabled = false;
                bool done = await App.UpdateAdminHelperAsync();
                if (done) update.Visibility = Visibility.Collapsed;
                else update.IsEnabled = true;
            });
            adminControls.Children.Add(update);
        }
        adminControls.Children.Add(admin);
        int tap = App.Settings.AltTwice ? (App.Settings.TapKey == "ctrl" ? 2 : 1) : 0;
        Group(Strings.Get("Shortcuts"), row, barRow,
            Row(Strings.Get("TapTwice"), Strings.Get("TapTwiceNote"), Choice(tap, App.SetTapTwice, "Off", "LeftAlt", "Ctrl")),
            Row(Strings.Get("AdminWindows"), Strings.Get("AdminWindowsNote"), adminControls));
    }

    private void BuildAppearance()
    {
        Settings s = App.Settings;
        Group(null,
            Row(Strings.Get("Icons"), Strings.Get("PlateNote"), Choice(s.Icons == "plain" ? 1 : 0, i =>
            {
                s.Icons = i == 1 ? "plain" : "plate";
                Store.SaveSettings(s);
                App.Pad?.RefreshTiles();
            }, "Plate", "Plain")),
            Row(Strings.Get("PadTheme"), Strings.Get("PadThemeNote"), Choice(Math.Max(0, Array.IndexOf(Themes, s.Theme)), i =>
            {
                s.Theme = Themes[i];
                Store.SaveSettings(s);
                App.FollowTheme();
            }, "System", "Light", "Dark")),
            Row(Strings.Get("Grid"), null, Choice(Array.IndexOf(Grids, App.Board.Layout.Grid), i =>
            {
                App.Board.SetGrid(Grids[i]);
                App.Board.Save();
                App.Pad?.RefreshTiles();
            }, "Roomy", "Standard", "Dense")),
            Row(Strings.Get("Background"), Strings.Get("GlassNote"), Choice(s.Background == "glass" ? 1 : 0, i =>
            {
                s.Background = i == 1 ? "glass" : "wallpaper";
                Store.SaveSettings(s);
                App.Pad?.ApplyBackground();
            }, "Wallpaper", "Glass")),
            Row(Strings.Get("CoverTaskbar"), null, Switch(s.CoverTaskbar, on =>
            {
                s.CoverTaskbar = on;
                Store.SaveSettings(s);
                App.Pad?.ApplyPresenter(force: true);
            })));
    }

    private void BuildSearch()
    {
        Settings s = App.Settings;
        bool running = Everything.IsRunning;
        StackPanel state = new() { Orientation = Orientation.Horizontal, Spacing = 12 };
        state.Children.Add(new Label { Text = Strings.Get(running ? "Running" : "NotRunning"), Kind = running ? "Success" : "Warning", VerticalAlignment = VerticalAlignment.Center });
        if (!running && Everything.ExePath() != null)
            state.Children.Add(ActionButton("Start", () =>
            {
                Everything.StartNow();
                Task.Delay(1500).ContinueWith(_ => DispatcherQueue.Post(_window.RefreshPage));
            }));
        Group(null,
            Row(Strings.Get("ThisPC"), null, Switch(s.ThisPc, on =>
            {
                s.ThisPc = on;
                Store.SaveSettings(s);
                if (on) Everything.EnsureRunning();
            })),
            Row("Everything", Strings.Get(Everything.ExePath() == null ? "EverythingNotInstalled" : "EverythingNote"), state));
        // The search bar's website guesses (8 Dec 2026): off, Chrome's history isn't read at all.
        Group(null, Row(Strings.Get("WebsiteGuesses"), Strings.Get("WebsiteGuessesNote"), Switch(s.Websites, on =>
        {
            s.Websites = on;
            Store.SaveSettings(s);
            if (!on) Websites.Forget();
        })));
        FolderList(Strings.Get("BoostFolders"), s.Boost);
        FolderList(Strings.Get("SkipFolders"), s.Skip);
        Group(null, Row(Strings.Get("ClearHistory"), null, ActionButton("Clear", () =>
        {
            Usage.Clear();
            _window.ShowToast(Strings.Get("Cleared"));
        })));
    }

    /// <summary>Boost and Skip folders: one row per folder, then a row to add one.</summary>
    private void FolderList(string head, List<string> folders)
    {
        List<FrameworkElement> rows = new();
        foreach (string folder in folders)
        {
            string f = folder;
            Button remove = IconButton(Glyphs.Delete, "Remove", () =>
            {
                folders.Remove(f);
                Store.SaveSettings(App.Settings);
                _window.RefreshPage();
            });
            Grid row = Row(Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder, folder, remove);
            rows.Add(row);
        }
        rows.Add(Row(Strings.Get("AddFolder"), null, ActionButton("Add", async () =>
        {
            FolderPicker picker = new();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_window));
            StorageFolder? chosen = await picker.PickSingleFolderAsync();
            if (chosen == null || folders.Contains(chosen.Path, StringComparer.OrdinalIgnoreCase)) return;
            folders.Add(chosen.Path);
            Store.SaveSettings(App.Settings);
            _window.RefreshPage();
        })));
        Group(head, rows.ToArray());
    }

    private static Button ActionButton(string word, Func<Task> run)
    {
        Button button = new() { Content = Strings.Get(word) };
        button.Click += async (_, _) => await run();
        Motion.AddPressScale(button);
        return button;
    }

    /// <summary>
    /// Export, Import, and the last 10 backups, each to restore or delete. Import and Restore back up
    /// the layout first and offer Undo; a deleted backup goes to the Recycle Bin, also with Undo.
    /// </summary>
    private void BuildStorage()
    {
        Group(null,
            Row(Strings.Get("Export"), Strings.Get("ExportNote"), ActionButton("Export", async () =>
            {
                FileSavePicker picker = new() { SuggestedFileName = "Launchpad layout" };
                picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_window));
                StorageFile? file = await picker.PickSaveFileAsync();
                if (file == null) return;
                // A place with no path of its own (a phone, a library), a full disk or no access: said, rather than an
                // error that went unsaid and made Launchpad start afresh later.
                try
                {
                    if (string.IsNullOrEmpty(file.Path)) throw new IOException("no path");
                    await File.WriteAllTextAsync(file.Path, App.ExportLayout());
                    _window.ShowToast(Strings.Get("Exported"));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    ThisApp.Log($"export: {e.Message}");
                    _window.ShowToast(Strings.Get("NotSaved"));
                }
            })),
            Row(Strings.Get("Import"), null, ActionButton("Import", async () =>
            {
                FileOpenPicker picker = new();
                picker.FileTypeFilter.Add(".json");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_window));
                StorageFile? file = await picker.PickSingleFileAsync();
                if (file == null) return;
                string text;
                try
                {
                    if (string.IsNullOrEmpty(file.Path)) throw new IOException("no path");
                    text = await File.ReadAllTextAsync(file.Path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    ThisApp.Log($"import: {e.Message}");
                    _window.ShowToast(Strings.Get("NotRead"));
                    return;
                }
                Replace(text, "Imported");
            })));

        List<FrameworkElement> rows = new();
        foreach (string backup in Store.Backups().Take(10))
        {
            string file = backup;
            StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(ActionButton("Restore", () =>
            {
                string text;
                try
                {
                    text = File.ReadAllText(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _window.ShowToast(Strings.Get("NotRead"));
                    return;
                }
                Replace(text, "Restored");
            }));
            buttons.Children.Add(IconButton(Glyphs.Delete, "Delete", () => DeleteBackup(file)));
            rows.Add(Row(BackupName(file), null, buttons));
        }
        if (rows.Count == 0) rows.Add(Row(Strings.Get("None"), null, null));
        Group(Strings.Get("Backups"), rows.ToArray());
    }

    /// <summary>
    /// A backup to the Recycle Bin. Undo writes it back as it was, under the same name (which says
    /// when it was made) and with the same file time.
    /// </summary>
    private void DeleteBackup(string file)
    {
        byte[] bytes;
        DateTime written;
        try
        {
            bytes = File.ReadAllBytes(file);
            written = File.GetLastWriteTime(file);
        }
        catch (IOException)
        {
            _window.ShowToast(Strings.Get("NotRead"));
            return;
        }
        if (!Store.Recycle(file))
        {
            _window.ShowToast(Strings.Get("NotDeleted"));
            return;
        }
        _window.RefreshPage();
        _window.ShowToast(Strings.Get("Deleted"), Strings.Get("Undo"), () =>
        {
            try
            {
                File.WriteAllBytes(file, bytes);
                File.SetLastWriteTime(file, written);
            }
            catch (IOException e)
            {
                ThisApp.Log($"undo delete backup: {e.Message}");
            }
            _window.RefreshPage();
        });
    }

    /// <summary>Puts a whole layout in place, with Undo in the toast (while nothing else has changed the layout since).</summary>
    private void Replace(string json, string word)
    {
        if (App.ReplaceLayout(json) is not { } before)
        {
            _window.ShowToast(Strings.Get("NotRead"));
            return;
        }
        string after = App.Board.Snapshot();
        _window.RefreshPage();
        _window.ShowToast(Strings.Get(word), Strings.Get("Undo"), () =>
        {
            if (App.Board.Snapshot() != after)
            {
                _window.ShowToast(Strings.Get("CantUndo"));
                return;
            }
            App.ReplaceLayout(before);
            _window.RefreshPage();
        });
    }

    /// <summary>layout-20261116-140312.json → 16 Nov 2026, 14:03 (or 2026年11月16日 14:03).</summary>
    private static string BackupName(string file)
    {
        string stamp = Path.GetFileNameWithoutExtension(file).Replace("layout-", "");
        if (!DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out DateTime when)) return stamp;
        return Strings.Chinese ?when.ToString("yyyy年M月d日 HH:mm") : when.ToString("d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Hidden items: each hidden app with its icon, Show to put it back at the end of the last page,
    /// and Remove to take it off the Launchpad for good. Both offer Undo. The same apps open in a
    /// panel inside the Launchpad, from Hidden in the empty-space menu.
    /// </summary>
    private void BuildHidden()
    {
        List<FrameworkElement> rows = new();
        foreach (string id in App.Board.Layout.Hidden.ToList())
        {
            if (App.Board.Get(id) is not { } item) continue;
            Button remove = IconButton(Glyphs.Delete, "Remove", () => ChangeHidden("Removed", () => App.Board.Remove(id)));
            StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(ActionButton("Show", () => ChangeHidden("Shown", () => App.Board.Unhide(id))));
            buttons.Children.Add(remove);
            rows.Add(IconRow(item, buttons));
        }
        if (rows.Count == 0)
        {
            _body.Children.Add(new EmptyState { Icon = "View", Title = Strings.Get("NothingHidden"), Line = Strings.Get("NothingHiddenLine") });
            return;
        }
        Group(null, rows.ToArray());
    }

    /// <summary>Show or Remove for a hidden app: saved and shown at once, with Undo in the toast (while nothing else has changed the layout since).</summary>
    private void ChangeHidden(string word, Action change)
    {
        string before = App.Board.Snapshot();
        change();
        string after = App.Board.Snapshot();
        App.Board.Save();
        App.Pad?.RefreshTiles();
        _window.RefreshPage();
        _window.ShowToast(Strings.Get(word), Strings.Get("Undo"), () =>
        {
            if (App.Board.Snapshot() != after)
            {
                _window.ShowToast(Strings.Get("CantUndo"));
                return;
            }
            App.Board.Restore(before);
            App.Board.Save();
            App.Pad?.RefreshTiles();
            _window.RefreshPage();
        });
    }

    /// <summary>A row with the app's icon, as the Launchpad draws it, before its name.</summary>
    private Grid IconRow(Item item, FrameworkElement control)
    {
        Grid row = Row(item.Name, null, control);
        row.ColumnDefinitions.Insert(0, new ColumnDefinition { Width = GridLength.Auto });
        foreach (FrameworkElement child in row.Children.OfType<FrameworkElement>()) Grid.SetColumn(child, Grid.GetColumn(child) + 1);
        double scale = _window.Content?.XamlRoot?.RasterizationScale ?? 1.5;
        FrameworkElement icon = Launchpad.Pad.Plates.Make(App.Board, item, 32, App.Settings.Icons == "plain", scale);
        icon.VerticalAlignment = VerticalAlignment.Center;
        // Missing apps show faded, as on the grid.
        if (item.Missing) icon.Opacity = 0.4;
        row.Children.Add(icon);
        return row;
    }

    private void BuildAdvanced()
    {
        Group(Strings.Get("Advanced"),
            Row(Strings.Get("RebuildIcons"), null, ActionButton("Start", () =>
            {
                App.RebuildIcons();
                _window.ShowToast(Strings.Get("Loading"));
            })),
            Row(Strings.Get("ResetLayout"), Strings.Get("ResetNote"), ActionButton("Reset", async () =>
            {
                if (await Dialogs.Confirm(this, Strings.Get("ResetTitle"), Strings.Get("ResetBody"), Strings.Get("Reset"), destructive: true))
                {
                    App.ResetLayout();
                    _window.ShowToast(Strings.Get("Done"));
                }
            })),
            Row(Strings.Get("RemoveFromPc"), Strings.Get("RemoveFromPcNote"), ActionButton("Remove", async () =>
            {
                (bool chosen, bool deleteData) = await Dialogs.ConfirmWithSwitch(this, Strings.Get("RemoveFromPcTitle"), Strings.Get("RemoveFromPcBody"),
                    Strings.Get("Remove"), destructive: true, Strings.Get("DeleteDataToo"));
                if (chosen) App.RemoveFromThisPc(deleteData);
            }, danger: true)));
    }

    private void BuildAbout()
    {
        // The version with the day it was built: two copies of 0.1.0 can differ (2 Dec 2026).
        string version = App.BuildDate is { } built
            ? $"{ThisApp.Version} · {(Strings.Chinese ? built.ToString("yyyy年M月d日") : built.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture))}"
            : ThisApp.Version;
        string log = Path.Combine(ThisApp.DataDir, "error.log");
        Group(Strings.Get("About"),
            Row(Strings.Get("Version"), null, new TextBlock { Text = version, Style = Res<Style>("PaCaption") }),
            Row(Strings.Get("DataFolder"), Store.Dir, ActionButton("Open", () => OpenFolder(Store.Dir))),
            // Errors go to %AppData%, the layout to %LocalAppData%: two folders.
            Row(Strings.Get("ErrorLog"), ThisApp.DataDir, ActionButton("Open", () =>
            {
                if (File.Exists(log)) Apps.ShowInFolder(log);
                else OpenFolder(ThisApp.DataDir);
            })));
    }

    private static void OpenFolder(string folder) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
}
