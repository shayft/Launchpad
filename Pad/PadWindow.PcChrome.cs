using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using PersonalApps;
using Windows.Foundation;
using Windows.System;

namespace Launchpad.Pad;

/// <summary>
/// What surrounds a PC folder's list in the panel, laid out as an Explorer window, clean and quiet (Gu, 10 Dec 2026:
/// "manage the page, making it clear, beautiful and clean"): the folder's name large above the panel, as a Launchpad
/// folder's; inside, from the top, the tabs (only when there are two or more), the address bar (back, forward, up, the
/// path, Refresh, Open in Explorer), the command bar (New, Cut, Copy, Paste, Rename, Share, Delete; Sort, View,
/// Preview, More), then the navigation pane, the list and the preview pane side by side, and the status bar. Icons
/// carry the commands; their names show on hovering.
/// </summary>
internal sealed partial class PadWindow
{
    private Grid? _pcShell;
    private readonly StackPanel _pcTabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly StackPanel _pcCrumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _pcCrumbHost = new() { Tag = "solid", Background = PadBrushes.Clear };
    private TextBox? _pcPathBox;
    private readonly Grid _pcContent = new();
    private readonly StackPanel _pcNav = new() { Spacing = 1 };
    private readonly ScrollViewer _pcNavScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly Border _pcPreview = new() { Tag = "solid", Background = PadBrushes.Clear };
    private readonly TextBlock _pcStatusBar = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly Dictionary<string, (Border Button, Func<List<PcEntry>, bool> Enabled)> _pcButtons = new();
    private readonly List<(Border Item, string Path)> _pcNavItems = new();
    private string? _pcNavFor;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _pcPreviewTimer;
    private CancellationTokenSource? _pcSizing;

    private double PcBarH => Math.Round(44 * TextK);
    private double PcCommandsH => Math.Round(42 * TextK);
    private double PcTabsH => Math.Round(36 * TextK);
    private double PcStatusH => Math.Round(28 * TextK);

    /// <summary>The panel's whole inside for a PC folder. Made once.</summary>
    private Grid PcShell()
    {
        if (_pcShell != null) return _pcShell;
        Grid shell = new() { Padding = new Thickness(12, 8, 12, 4), Background = PadBrushes.Clear, Tag = "solid" };
        for (int i = 0; i < 5; i++) shell.RowDefinitions.Add(new RowDefinition { Height = i == 3 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

        ScrollViewer tabs = new() { Content = _pcTabStrip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled };
        shell.Children.Add(tabs);

        Grid bar = PcAddressBar();
        Grid.SetRow(bar, 1);
        shell.Children.Add(bar);

        Grid commands = PcCommandBar();
        Grid.SetRow(commands, 2);
        shell.Children.Add(commands);

        _pcContent.ColumnDefinitions.Add(new ColumnDefinition());
        _pcContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _pcContent.ColumnDefinitions.Add(new ColumnDefinition());
        _pcNavScroll.Content = _pcNav;
        _pcNavScroll.Padding = new Thickness(0, 4, 8, 4);
        Border navBox = new() { Child = _pcNavScroll, BorderBrush = new SolidColorBrush(PadColors.Line(0.12)), BorderThickness = new Thickness(0, 0, 1, 0), Margin = new Thickness(0, 0, 8, 0) };
        _pcContent.Children.Add(navBox);
        Grid list = PcList();
        Grid.SetColumn(list, 1);
        _pcContent.Children.Add(list);
        _pcPreview.BorderBrush = new SolidColorBrush(PadColors.Line(0.12));
        _pcPreview.BorderThickness = new Thickness(1, 0, 0, 0);
        _pcPreview.Padding = new Thickness(16, 6, 6, 6);
        _pcPreview.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_pcPreview, 2);
        _pcContent.Children.Add(_pcPreview);
        Grid.SetRow(_pcContent, 3);
        shell.Children.Add(_pcContent);

        _pcStatusBar.Foreground = PadBrushes.Muted;
        _pcStatusBar.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetRow(_pcStatusBar, 4);
        shell.Children.Add(_pcStatusBar);
        _pcShell = shell;
        return shell;
    }

    /// <summary>Back, forward and up; the path, each part a step; Refresh and Open in Explorer.</summary>
    private Grid PcAddressBar()
    {
        Grid bar = new() { ColumnSpacing = 2 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Add(PcButton("back", Glyphs.Back, "Back", PcBack, _ => _pc?.Tab.Back.Count > 0), 0);
        Add(PcButton("forward", "", "Forward", PcForward, _ => _pc?.Tab.Forward.Count > 0), 1);
        Add(PcButton("up", "", "Up", PcUp, _ => _pc?.Path.Length > 0), 2);
        Border path = new()
        {
            Child = _pcCrumbHost,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(PadColors.Field(0.07)),
            BorderBrush = new SolidColorBrush(PadColors.Line(0.12)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(8, 4, 8, 4),
            Padding = new Thickness(6, 0, 6, 0),
            Tag = "solid",
        };
        _pcCrumbHost.Children.Add(_pcCrumbs);
        // A click beside the parts makes the path typeable, as Explorer's address bar.
        _pcCrumbHost.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            PcEditPath();
        };
        Add(path, 3);
        Add(PcButton("refresh", Glyphs.TryAgain, "Refresh", () => PcRefresh(), _ => _pc != null), 4);
        Add(PcButton("explorer", ExplorerGlyph, "OpenInExplorer", () => PcExplorer(_pc!.Path), _ => _pc != null), 5);
        return bar;

        void Add(FrameworkElement e, int column)
        {
            Grid.SetColumn(e, column);
            bar.Children.Add(e);
        }
    }

    /// <summary>Explorer's command bar: New, Cut, Copy, Paste, Rename, Share, Delete on the left; Sort, Group, View, Preview and More on the right.</summary>
    private Grid PcCommandBar()
    {
        Grid bar = new() { Margin = new Thickness(0, 0, 0, 6) };
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel left = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
        left.Children.Add(PcButton("new", Glyphs.Add, "NewMenu", () => PcNewMenu(_pcButtons["new"].Button), _ => PcCanMakeHere, text: true, menu: true));
        left.Children.Add(Divider());
        left.Children.Add(PcButton("cut", "", "Cut", () => PcCopy(cut: true), PcCanChangeIn));
        left.Children.Add(PcButton("copy", Glyphs.Copy, "Copy", () => PcCopy(cut: false), p => p.Count > 0));
        left.Children.Add(PcButton("paste", Glyphs.Paste, "Paste", PcPaste, _ => PcCanMakeHere && FileOps.CanPaste));
        left.Children.Add(PcButton("rename", Glyphs.Rename, "Rename", PcBeginRename, PcCanChangeIn));
        left.Children.Add(PcButton("share", "", "Share", () => PcVerb("Windows.ModernShare", closes: true), p => p.Count > 0 && p.All(e => !e.IsFolder)));
        left.Children.Add(PcButton("delete", Glyphs.Delete, "Delete", () => PcDelete(forGood: ShiftDown()), PcCanChangeIn));
        bar.Children.Add(left);
        StackPanel right = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
        right.Children.Add(PcButton("sort", "", "SortBy", () => PcSortMenu(_pcButtons["sort"].Button), _ => _pc != null, text: true, menu: true));
        right.Children.Add(PcButton("group", "", "GroupBy", () => PcGroupMenu(_pcButtons["group"].Button), _ => _pc?.Path.Length > 0, text: true, menu: true));
        right.Children.Add(PcButton("view", "", "View", () => PcViewMenu(_pcButtons["view"].Button), _ => _pc != null, text: true, menu: true));
        right.Children.Add(PcButton("preview", "", "PreviewPane", PcTogglePreview, _ => _pc != null));
        right.Children.Add(PcButton("more", Glyphs.More, "More", () => PcMoreMenu(_pcButtons["more"].Button), _ => _pc != null));
        Grid.SetColumn(right, 1);
        bar.Children.Add(right);
        return bar;

        Border Divider() => new() { Width = 1, Height = 20, Margin = new Thickness(6, 0, 6, 0), Background = new SolidColorBrush(PadColors.Line(0.16)), VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>
    /// A command bar button: its icon, its name beside it for the few that open a menu (New, Sort, View), else only
    /// on hovering. Dimmed while it can't be used, as Explorer's are.
    /// </summary>
    /// <param name="enabled">Whether it can be used, told what is picked.</param>
    private Border PcButton(string id, string glyph, string word, Action run, Func<List<PcEntry>, bool> enabled, bool text = false, bool menu = false)
    {
        StackPanel inside = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        inside.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Foreground = PadBrushes.Text });
        if (text) inside.Children.Add(new TextBlock { Text = Strings.Get(word), FontSize = 13.5, Foreground = PadBrushes.Text, VerticalAlignment = VerticalAlignment.Center });
        if (menu) inside.Children.Add(new FontIcon { Glyph = "", FontSize = 9, Foreground = PadBrushes.Muted, Margin = new Thickness(-2, 2, 0, 0) });
        Border b = new()
        {
            Child = inside,
            Height = Math.Round(34 * TextK),
            MinWidth = Math.Round(36 * TextK),
            Padding = new Thickness(text ? 10 : 0, 0, text ? 10 : 0, 0),
            CornerRadius = new CornerRadius(6),
            Background = PadBrushes.Clear,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "solid",
        };
        inside.HorizontalAlignment = HorizontalAlignment.Center;
        ToolTipService.SetToolTip(b, Strings.Get(word));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, Strings.Get(word));
        b.PointerEntered += (_, _) =>
        {
            if (enabled(PcPicked())) b.Background = PadBrushes.Hover;
        };
        b.PointerExited += (_, _) => b.Background = PadBrushes.Clear;
        b.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (SecondOfDoubleClick(e) && !menu) return;
            if (enabled(PcPicked())) run();
        };
        _pcButtons[id] = (b, enabled);
        return b;
    }

    /// <summary>
    /// Each button as usable or dimmed, now. What is picked is worked out once for them all: each worked it out for itself,
    /// going through every row (six times for a click, 14 Dec 2026).
    /// </summary>
    private void PcCommandStates(List<PcEntry>? picked = null)
    {
        picked ??= PcPicked();
        foreach ((Border b, Func<List<PcEntry>, bool> enabled) in _pcButtons.Values) b.Opacity = enabled(picked) ? 1 : 0.35;
        if (_pcButtons.TryGetValue("preview", out var p)) p.Button.Background = _board.Settings.PcPreview ? _pcToggled ??= new(PadColors.Field(0.12)) : PadBrushes.Clear;
    }

    /// <summary>A toggle that is on (the preview pane's).</summary>
    private SolidColorBrush? _pcToggled;

    /// <summary>The panel's size and place for a PC folder, and all it holds. Called from LayoutFolder.</summary>
    private void LayoutPc()
    {
        if (_pc is not { } pc) return;
        Grid shell = PcShell();
        if (_folderPanel.Child != shell) _folderPanel.Child = shell;
        _folderPanel.CornerRadius = new CornerRadius(PcCorner);
        _folderName.Visibility = Visibility.Visible;
        _folderName.Text = PcFolderName(pc, pc.Path);
        double k = TextK;
        bool nav = _board.Settings.PcNavigation, preview = _board.Settings.PcPreview;
        double navW = nav ? Math.Round(200 * k) : 0, previewW = preview ? Math.Round(300 * k) : 0;
        double width = Math.Min(_m.W * 0.94, navW + 1000 * k + previewW + 24);
        _pcContent.ColumnDefinitions[0].Width = new GridLength(navW);
        _pcContent.ColumnDefinitions[2].Width = new GridLength(previewW);
        _pcContent.Children[0].Visibility = nav ? Visibility.Visible : Visibility.Collapsed;
        _pcPreview.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        double tabs = pc.Tabs.Count > 1 ? PcTabsH : 0;
        _pcShell!.RowDefinitions[0].Height = new GridLength(tabs);
        double chrome = 8 + tabs + PcBarH + PcCommandsH + 6 + PcStatusH + 4;
        _pcShell.RowDefinitions[1].Height = new GridLength(PcBarH);
        _pcShell.RowDefinitions[2].Height = new GridLength(PcCommandsH);
        _pcShell.RowDefinitions[4].Height = new GridLength(PcStatusH);

        // The list: its heads, and as many rows as fit up to 84% of the screen's height, at least room for the panes.
        foreach ((Border cell, TextBlock text, FontIcon arrow, string key) in _pcHeads)
        {
            text.Text = key == "name" ? Strings.Get("Name") : PcHeadWord(key);
            PcSort? sort = key == "name" ? PcSort.Name : PcColumnLooks[key].Sort;
            bool sorted = sort == pc.Tab.By && pc.Filter.Length == 0 && pc.Path.Length > 0;
            arrow.Glyph = pc.Tab.Down ? "" : "";
            arrow.Visibility = sorted ? Visibility.Visible : Visibility.Collapsed;
            cell.Visibility = key == "name" || PcShows(key) ? Visibility.Visible : Visibility.Collapsed;
        }
        PcFitColumns(pc);
        PcColumns(_pcListHead);
        foreach (PcListRow slot in _pcPool) PcColumns(slot.Row);
        _pcListHead.Height = PcHeadH;
        double rowH = PcRowH;
        int count = pc.Rows.Count;
        _pcEmpty.Text = Strings.Get(pc.Filter.Length > 0 ? "NoResults" : "FolderIsEmpty");
        _pcEmpty.Foreground = PadBrushes.Muted;
        _pcEmpty.Margin = new Thickness(0, (rowH - 18 * k) / 2 + 8, 0, 0);
        _pcEmpty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // A row's worth of empty space after the last, as Explorer leaves: there a click picks nothing, a box can be
        // drawn and the folder's own menu opened, however full the list.
        _pcRowsHost.Height = (Math.Max(1, count) + 1) * rowH;
        double nameRow = FolderNameHeight + 10;
        double most = Math.Max(300 * k, _m.H * 0.86 - chrome - nameRow - (_m.SearchTop + _m.SearchRow));
        // As tall as the tallest tab needs, so switching tabs doesn't change its size (Gu, 12 Dec 2026).
        int tallest = Math.Max(count, pc.Tabs.Max(t => t.Rows));
        double listNeeded = PcHeadH + 7 + Math.Max(3, tallest) * rowH + 6;
        double content = Math.Clamp(listNeeded, Math.Min(most, 330 * k), most);
        _pcScrollList.Height = content - PcHeadH - 7;
        _pcRowsHost.MinHeight = _pcScrollList.Height;
        // The scroll bar gets room of its own at the right, heads and rows alike, when there is something to scroll:
        // over the rows, it covered the sizes (Gu, 11 Dec 2026).
        double room = _pcRowsHost.Height > _pcScrollList.Height + 0.5 ? 16 : 0;
        if (_pcRowsHost.Margin.Right != room)
        {
            _pcRowsHost.Margin = new Thickness(0, 0, room, 0);
            _pcListHead.Margin = new Thickness(0, 0, room, 0);
        }
        double panelHeight = chrome + content;
        double top = Math.Max(nameRow + _m.SearchTop + _m.SearchRow + 4, (_m.H - panelHeight + nameRow) / 2);
        _folderPanel.Margin = new Thickness((_m.W - width) / 2, top, 0, 0);
        _folderPanel.Width = width;
        _folderPanel.Height = panelHeight;
        _folderPanelRect = new Rect((_m.W - width) / 2, top, width, panelHeight);
        _folderNameRow.Height = FolderNameHeight;
        _folderNameRow.Width = double.NaN;
        _folderNameRow.MaxWidth = 900;
        _folderNameRow.Margin = new Thickness(0, top - FolderNameHeight - 10, 0, 0);
        PcTabs();
        PcCrumbs();
        PcNavigation();
        List<PcEntry> picked = PcPicked();
        PcCommandStates(picked);
        PcStatusText(picked);
        FillPcList();
    }

    /// <summary>Back to how a Launchpad folder's panel looks. Called from LayoutFolder.</summary>
    private void LayoutLaunchpadFolder()
    {
        if (_folderInside != null && _folderPanel.Child != _folderInside) _folderPanel.Child = _folderInside;
        _folderPanel.CornerRadius = new CornerRadius(FolderCorner);
        _folderName.Visibility = Visibility.Visible;
        _folderNameRow.Width = double.NaN;
        _folderNameRow.MaxWidth = 900;
    }

    /// <summary>The tabs, each with its folder's icon and name, and a × on the one in front and on hovering; a + for another.</summary>
    /// <param name="again">Made again though they haven't changed: a drag over one left its background changed.</param>
    private void PcTabs(bool again = false)
    {
        if (_pc is not { } pc) return;
        // Made only when they change: every layout of the panel made every tab anew (0.5 ms for two, 14 Dec 2026).
        string tabs = $"{pc.TabIndex}|{TextK}|{string.Join('|', pc.Tabs.Select(t => t.Path))}";
        if (!again && _pcTabsView == pc && _pcTabsFor == tabs) return;
        _pcTabsView = pc;
        _pcTabsFor = tabs;
        PcClearTargets(_pcTabStrip);
        if (pc.Tabs.Count < 2) return;
        for (int i = 0; i < pc.Tabs.Count; i++)
        {
            int index = i;
            PcTab tab = pc.Tabs[i];
            bool front = i == pc.TabIndex;
            StackPanel inside = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            Image icon = PcIcon(tab.Path.Length == 0 ? "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" : tab.Path, 16);
            inside.Children.Add(icon);
            inside.Children.Add(new TextBlock { Text = PcFolderName(pc, tab.Path), FontSize = 13, MaxWidth = 160, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = front ? PadBrushes.Text : PadBrushes.Muted, VerticalAlignment = VerticalAlignment.Center });
            Border close = new() { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), Background = PadBrushes.Clear, Tag = "solid", Opacity = front ? 1 : 0, Child = new FontIcon { Glyph = Glyphs.Close, FontSize = 9, Foreground = PadBrushes.Muted } };
            ToolTipService.SetToolTip(close, Strings.Get("CloseTab"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(close, Strings.Get("CloseTab"));
            close.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                PcCloseTab(index);
            };
            inside.Children.Add(close);
            Border b = new()
            {
                Child = inside,
                Height = PcTabsH - 6,
                Padding = new Thickness(12, 0, 6, 0),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(front ? PadColors.Field(0.14) : Colors.Transparent),
                Tag = "solid",
            };
            b.PointerEntered += (_, _) =>
            {
                close.Opacity = 1;
                if (!front) b.Background = PadBrushes.Hover;
            };
            b.PointerExited += (_, _) =>
            {
                close.Opacity = front ? 1 : 0;
                if (!front) b.Background = PadBrushes.Clear;
            };
            b.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                if (e.GetCurrentPoint(b).Properties.IsMiddleButtonPressed) PcCloseTab(index);
                else if (!front) PcSwitchTab(index);
            };
            PcDropTarget(_pcTabStrip, b, () => tab.Path);
            _pcTabStrip.Children.Add(b);
        }
        Border add = new() { Width = 30, Height = PcTabsH - 6, CornerRadius = new CornerRadius(8), Background = PadBrushes.Clear, Tag = "solid", Child = new FontIcon { Glyph = Glyphs.Add, FontSize = 12, Foreground = PadBrushes.Muted } };
        ToolTipService.SetToolTip(add, Strings.Get("NewTab"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(add, Strings.Get("NewTab"));
        add.PointerEntered += (_, _) => add.Background = PadBrushes.Hover;
        add.PointerExited += (_, _) => add.Background = PadBrushes.Clear;
        add.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            // A new tab opens This PC, as Explorer's opens Home (Gu, 12 Dec 2026).
            PcNewTab("");
        };
        _pcTabStrip.Children.Add(add);
    }

    /// <summary>What the tabs and the path were last made for (see PcTabs and PcCrumbs).</summary>
    private PcView? _pcTabsView;
    private string? _pcTabsFor, _pcCrumbsFor;

    /// <summary>An item's own small icon, for the tabs, the navigation pane and the preview.</summary>
    private Image PcIcon(string path, double size)
    {
        Image icon = new() { Width = Math.Round(size * TextK), Height = Math.Round(size * TextK), VerticalAlignment = VerticalAlignment.Center };
        _otherIconImages.Add(icon);
        if (_otherIconImages.Count > 200) _otherIconImages.RemoveRange(0, 100);
        lock (_iconsAsked) _otherIconsWanted.Add(path);
        LoadFileIcon(path, System.IO.Path.GetFileName(path), true, icon, own: true);
        return icon;
    }

    /// <summary>
    /// The path in the address bar: This PC, the drive, then each folder down to the one shown, each opening its
    /// folder (and taking dropped items). Every part shows while there is room (Gu, 12 Dec 2026: no "…" when it fits);
    /// a path too long for the bar keeps its first two parts and as many of its last as fit, with "…" between.
    /// </summary>
    private void PcCrumbs()
    {
        if (_pc is not { } pc || _pcPathBox?.Visibility == Visibility.Visible) return;
        // Made only when the folder, the bar's room or the language changes: every layout of the panel made and measured
        // them anew (1 ms). The language too, as This PC's word is in it (it stayed in the old one, 15 Dec 2026).
        string made = $"{pc.Path}|{PcCrumbRoom()}|{TextK}|{Strings.Chinese}";
        if (_pcCrumbsFor == made) return;
        _pcCrumbsFor = made;
        PcClearTargets(_pcCrumbs);
        List<string> chain = new() { "" };
        if (pc.Path.Length > 0)
        {
            List<string> parts = new();
            for (string? p = pc.Path; !string.IsNullOrEmpty(p); p = System.IO.Path.GetDirectoryName(p.TrimEnd('\\')))
            {
                parts.Insert(0, p.Length == 2 ? p + "\\" : p);
                if (p.TrimEnd('\\').Length <= 2) break;
            }
            chain.AddRange(parts);
        }
        List<Border> crumbs = chain.Select((path, i) => PcCrumb(path, i == chain.Count - 1)).ToList();
        Size any = new(double.PositiveInfinity, double.PositiveInfinity);
        foreach (Border b in crumbs) b.Measure(any);
        FontIcon Chevron() => new() { Glyph = "", FontSize = 9, Foreground = PadBrushes.Muted, Margin = new Thickness(4, 1, 4, 0) };
        TextBlock more = new() { Text = "…", FontSize = 13.5, Foreground = PadBrushes.Muted, VerticalAlignment = VerticalAlignment.Center };
        FontIcon probe = Chevron();
        probe.Measure(any);
        more.Measure(any);
        double chevron = probe.DesiredSize.Width, room = PcCrumbRoom();
        double Width(IEnumerable<UIElement> parts) => parts.Sum(e => e.DesiredSize.Width) + chevron * (parts.Count() - 1);
        // All of it if it fits; else This PC and the drive, "…", and the most of the end that fits (the last part at least).
        List<UIElement> shown = crumbs.Cast<UIElement>().ToList();
        if (Width(shown) > room && crumbs.Count > 3)
            for (int keep = crumbs.Count - 3; keep >= 1; keep--)
            {
                shown = crumbs.Take(2).Cast<UIElement>().Append(more).Concat(crumbs.Skip(crumbs.Count - keep)).ToList();
                if (Width(shown) <= room) break;
            }
        for (int i = 0; i < shown.Count; i++)
        {
            if (i > 0) _pcCrumbs.Children.Add(Chevron());
            _pcCrumbs.Children.Add(shown[i]);
        }
    }

    /// <summary>The address bar's room for the path: the panel's width less its padding, the five buttons and the box's edges.</summary>
    private double PcCrumbRoom()
    {
        double panel = double.IsNaN(_folderPanel.Width) ? _folderPanel.ActualWidth : _folderPanel.Width;
        if (panel <= 0) return double.PositiveInfinity;
        // The shell's padding (12 each side), five buttons and the spaces between the columns, the box's margins,
        // padding and border, and a little to spare for rounding.
        return panel - 24 - 5 * Math.Round(36 * TextK) - 5 * 2 - (16 + 12 + 2) - 6;
    }

    /// <summary>One part of the path: its name, opening its folder on a click, a new tab on a middle click, taking drops.</summary>
    private Border PcCrumb(string path, bool last)
    {
        string name = path.Length == 0 ? Strings.Get("ThisPC") : path.Length <= 3 ? path.TrimEnd('\\') : System.IO.Path.GetFileName(path.TrimEnd('\\'));
        TextBlock word = new() { Text = name, FontSize = 13.5, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = last ? PadBrushes.Text : PadBrushes.Muted, VerticalAlignment = VerticalAlignment.Center };
        Border b = new() { Child = word, Padding = new Thickness(6, 3, 6, 3), CornerRadius = new CornerRadius(5), Background = PadBrushes.Clear, Tag = "solid", VerticalAlignment = VerticalAlignment.Center };
        b.PointerEntered += (_, _) => b.Background = PadBrushes.Hover;
        b.PointerExited += (_, _) => b.Background = PadBrushes.Clear;
        b.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (e.GetCurrentPoint(b).Properties.IsMiddleButtonPressed) PcNewTab(path, show: false);
            else if (!last && !SecondOfDoubleClick(e)) PcGo(path, PcHow.Up);
        };
        PcDropTarget(_pcCrumbs, b, () => path);
        return b;
    }

    /// <summary>The path typed, as in Explorer's address bar (Ctrl+L, F4, Alt+D, or a click beside it): Enter goes there, Esc leaves it.</summary>
    private void PcEditPath()
    {
        if (_pc is not { } pc) return;
        if (_pcPathBox == null)
        {
            TextBox box = new() { FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Padding = new Thickness(6, 4, 6, 4), MinHeight = 0, IsSpellCheckEnabled = false };
            StyleText(box, Colors.Transparent);
            box.SelectionHighlightColor = new SolidColorBrush(PadColors.TextSelection);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    e.Handled = true;
                    PcPathTyped(box.Text);
                }
                else if (e.Key == VirtualKey.Escape)
                {
                    e.Handled = true;
                    EndPathEdit();
                }
            };
            box.LostFocus += (_, _) => EndPathEdit();
            HideClearButton(box);
            _pcCrumbHost.Children.Add(box);
            _pcPathBox = box;
        }
        _pcCrumbs.Visibility = Visibility.Collapsed;
        _pcPathBox.Visibility = Visibility.Visible;
        _pcPathBox.Text = pc.Path.Length == 0 ? Strings.Get("ThisPC") : pc.Path;
        _pcPathBox.Focus(FocusState.Programmatic);
        _pcPathBox.SelectAll();
    }

    private void EndPathEdit()
    {
        if (_pcPathBox == null || _pcPathBox.Visibility != Visibility.Visible) return;
        _pcPathBox.Visibility = Visibility.Collapsed;
        _pcCrumbs.Visibility = Visibility.Visible;
        PcCrumbs();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, GiveSearchKeyboard);
    }

    private void PcPathTyped(string typed)
    {
        string path = Environment.ExpandEnvironmentVariables(typed.Trim().Trim('"'));
        EndPathEdit();
        if (path.Length == 0 || path.Equals(Strings.Get("ThisPC"), StringComparison.OrdinalIgnoreCase) || path.Equals("This PC", StringComparison.OrdinalIgnoreCase))
        {
            PcGo("");
            return;
        }
        if (path.Length == 2 && path[1] == ':') path += "\\";
        // A path of its own is from the folder shown ("Projects", "..\Music"), as in Explorer: it was looked for in
        // Launchpad's own folder, whose files could then open.
        if (!Path.IsPathRooted(path))
        {
            if (_pc is not { } pc || pc.Path.Length == 0)
            {
                ShowToast(Strings.Get("CantFind"));
                return;
            }
            try
            {
                path = Path.GetFullPath(Path.Combine(pc.Path, path));
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                ShowToast(Strings.Get("CantFind"));
                return;
            }
        }
        if (Directory.Exists(path)) PcGo(Path.GetFullPath(path));
        else if (File.Exists(path))
        {
            Apps.Launch("path:" + path, null, admin: false);
            Close(returnFocus: false);
        }
        else ShowToast(Strings.Get("CantFind"));
    }

    /// <summary>
    /// The navigation pane: the folders pinned to it, Gu's own list (12 Dec 2026; Explorer's Desktop to Videos until
    /// changed, never the opened folder unless pinned), then This PC and its drives. A pinned folder is dragged up or
    /// down to reorder it; the folder shown is marked, or This PC for a folder on its drives.
    /// </summary>
    private void PcNavigation()
    {
        if (_pc is not { } pc || !_board.Settings.PcNavigation) return;
        List<string> pins = PcPins();
        string key = string.Join("|", pins);
        if (_pcNavFor != key || _pcNavView != pc)
        {
            _pcNavFor = key;
            _pcNavView = pc;
            int made = ++_pcNavMade;
            _pcNavDrag = null;
            PcClearTargets(_pcNav);
            _pcNavItems.Clear();
            foreach (string path in pins) Add(path, PcPinName(path), pinned: true);
            _pcNav.Children.Add(new Border { Height = 1, Margin = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(PadColors.Line(0.12)) });
            Add("", Strings.Get("ThisPC"), pinned: false);
            _ = AddDrives();

            async Task AddDrives()
            {
                List<PcEntry> drives = await ShellThread.Run(() => PcFolder.Drives(Icons.DriveKind));
                if (_pcNavMade != made) return;
                foreach (PcEntry d in drives) Add(d.FullPath, d.Name, pinned: false);
                PcNavMarks();
            }
        }
        PcNavMarks();

        void Add(string path, string name, bool pinned)
        {
            StackPanel inside = new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            inside.Children.Add(PcIcon(path.Length == 0 ? "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" : path, 16));
            inside.Children.Add(new TextBlock { Text = name, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = PadBrushes.Text, VerticalAlignment = VerticalAlignment.Center });
            Border b = new() { Child = inside, Height = Math.Round(30 * TextK), Padding = new Thickness(10, 0, 8, 0), CornerRadius = new CornerRadius(6), Background = PadBrushes.Clear, Tag = "solid" };
            b.PointerEntered += (_, _) =>
            {
                if (_pcNavDrag == null && _pcNavItems.FindIndex(n => n.Item == b) != _pcNavMark) b.Background = PadBrushes.Hover;
            };
            b.PointerExited += (_, _) =>
            {
                if (_pcNavDrag == null) PcNavMarks();
            };
            b.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                var props = e.GetCurrentPoint(b).Properties;
                if (props.IsMiddleButtonPressed) PcNewTab(path, show: false);
                // A right press goes nowhere: it gives the folder's menu (it went into the folder, Gu 12 Dec 2026).
                else if (!props.IsLeftButtonPressed || SecondOfDoubleClick(e)) return;
                // A pinned folder opens once the button is let go without moving; moved, it is dragged among the pinned.
                else if (pinned && b.CapturePointer(e.Pointer)) _pcNavDrag = new PcNavDragging(b, path, e.GetCurrentPoint(_pcNav).Position.Y);
                else PcNavGo(path);
            };
            if (pinned)
            {
                b.PointerMoved += (_, e) =>
                {
                    if (_pcNavDrag?.Item != b) return;
                    e.Handled = true;
                    PcNavDragTo(e.GetCurrentPoint(_pcNav).Position.Y);
                };
                b.PointerReleased += (_, e) =>
                {
                    if (_pcNavDrag?.Item != b) return;
                    e.Handled = true;
                    PcNavDrop();
                    b.ReleasePointerCapture(e.Pointer);
                };
                b.PointerCaptureLost += (_, _) =>
                {
                    if (_pcNavDrag?.Item == b) PcNavDrop(cancel: true);
                };
            }
            b.RightTapped += (_, e) =>
            {
                e.Handled = true;
                if (path.Length > 0) PcNavMenu(path, name, e.GetPosition(_stage));
            };
            PcDropTarget(_pcNav, b, () => path);
            _pcNav.Children.Add(b);
            _pcNavItems.Add((b, path));
        }
    }

    /// <summary>A pinned folder being dragged in the left pane: the row, its folder, where the press was, whether it has moved.</summary>
    private sealed class PcNavDragging(Border item, string path, double y)
    {
        public Border Item { get; } = item;
        public string Path { get; } = path;
        public double StartY { get; } = y;
        public bool Moved;
        public int To = -1;
    }

    private PcNavDragging? _pcNavDrag;
    private PcView? _pcNavView;
    private int _pcNavMade, _pcNavMark = -1;

    /// <summary>The folders pinned to the left pane, in their order.</summary>
    private List<string> PcPins() => _board.Layout.Sidebar ?? PcKnownFolders.Value.Select(k => k.Path).ToList();

    /// <summary>A folder pinned to the end of the left pane, or unpinned from it.</summary>
    private void PcPin(string path, bool pin)
    {
        List<string> pins = new(PcPins());
        pins.RemoveAll(p => SamePath(p, path));
        if (pin) pins.Add(path.Length > 3 ? path.TrimEnd('\\') : path);
        _board.Layout.Sidebar = pins;
        _board.Save();
        PcNavigation();
    }

    private static string PcPinName(string path) =>
        path.Length <= 3 ? path.TrimEnd('\\') : System.IO.Path.GetFileName(path.TrimEnd('\\'));

    private void PcNavGo(string path)
    {
        if (_pc != null && !SamePath(_pc.Path, path)) PcGo(path);
    }

    /// <summary>The pinned folder held follows the pointer, and those it passes make room.</summary>
    private void PcNavDragTo(double y)
    {
        if (_pcNavDrag is not { } d) return;
        double dy = y - d.StartY;
        if (!d.Moved && Math.Abs(dy) < 6) return;
        d.Moved = true;
        List<Border> pinned = _pcNavItems.Take(PcPins().Count).Select(n => n.Item).ToList();
        int from = pinned.IndexOf(d.Item);
        if (from < 0) return;
        double step = d.Item.ActualHeight + _pcNav.Spacing;
        int to = Math.Clamp(from + (int)Math.Round(dy / step), 0, pinned.Count - 1);
        // The row stays within the pinned ones.
        dy = Math.Clamp(dy, -from * step, (pinned.Count - 1 - from) * step);
        d.To = to;
        for (int i = 0; i < pinned.Count; i++)
        {
            double shift = i == from ? dy
                : from < to && i > from && i <= to ? -step
                : from > to && i >= to && i < from ? step
                : 0;
            pinned[i].RenderTransform = new TranslateTransform { Y = shift };
        }
        d.Item.Background = PadBrushes.Hover;
        Canvas.SetZIndex(d.Item, 1);
    }

    /// <summary>The button let go: a pinned folder moved to its new place (kept with the layout), or, not moved, opened.</summary>
    private void PcNavDrop(bool cancel = false)
    {
        if (_pcNavDrag is not { } d) return;
        _pcNavDrag = null;
        foreach ((Border b, _) in _pcNavItems) b.RenderTransform = null;
        Canvas.SetZIndex(d.Item, 0);
        if (!d.Moved)
        {
            if (!cancel) PcNavGo(d.Path);
            PcNavMarks();
            return;
        }
        List<string> pins = new(PcPins());
        int from = pins.FindIndex(p => SamePath(p, d.Path));
        if (cancel || from < 0 || d.To < 0 || d.To == from)
        {
            PcNavMarks();
            return;
        }
        string moving = pins[from];
        pins.RemoveAt(from);
        pins.Insert(d.To, moving);
        _board.Layout.Sidebar = pins;
        _board.Save();
        PcNavigation();
    }

    /// <summary>The folder shown is marked in the left pane; one not there, on a drive, marks This PC, which holds it (Gu, 12 Dec 2026).</summary>
    private void PcNavMarks()
    {
        if (_pc is not { } pc) return;
        int mark = pc.Path.Length == 0 ? -1 : _pcNavItems.FindIndex(n => n.Path.Length > 0 && SamePath(n.Path, pc.Path));
        if (mark < 0 && (pc.Path.Length == 0 || pc.Path.Length >= 3 && pc.Path[1] == ':' && pc.Path[2] == '\\'))
            mark = _pcNavItems.FindIndex(n => n.Path.Length == 0);
        _pcNavMark = mark;
        for (int i = 0; i < _pcNavItems.Count; i++)
            _pcNavItems[i].Item.Background = i == mark ? PadBrushes.Selected : PadBrushes.Clear;
    }

    /// <summary>Explorer's status bar: how many items, how many picked, and their size.</summary>
    private void PcStatusText(List<PcEntry>? picked = null)
    {
        if (_pc is not { } pc) return;
        int items = pc.Rows.Count(r => r.Entry != null);
        string text = items == 1 ? Strings.Get("OneItem") : string.Format(Strings.Get("Items"), items);
        picked ??= PcPicked();
        if (picked.Count > 0)
        {
            text += "      " + string.Format(Strings.Get("Selected"), picked.Count);
            long size = picked.Where(e => !e.IsFolder).Sum(e => e.Size);
            if (picked.Any(e => !e.IsFolder)) text += "      " + PcFolder.Bytes(size);
        }
        _pcStatusBar.Text = text;
    }

    // The preview pane: what is picked, as Explorer's preview and details panes show it.

    private void PcTogglePreview()
    {
        _board.Settings.PcPreview = !_board.Settings.PcPreview;
        if (!_board.Settings.PcPreview) _pcSizing?.Cancel();
        Store.SaveSettings(_board.Settings);
        LayoutFolder();
        PcPreviewSoon();
    }

    /// <summary>The preview follows what is picked, a moment after it changed (picking with the keys moves fast).</summary>
    private void PcPreviewSoon()
    {
        List<PcEntry> picked = PcPicked();
        PcStatusText(picked);
        PcCommandStates(picked);
        if (!_board.Settings.PcPreview || _pc == null) return;
        if (_pcPreviewTimer == null)
        {
            _pcPreviewTimer = DispatcherQueue.CreateTimer();
            _pcPreviewTimer.Interval = TimeSpan.FromMilliseconds(120);
            _pcPreviewTimer.IsRepeating = false;
            _pcPreviewTimer.Tick += (_, _) => PcShowPreview();
        }
        _pcPreviewTimer.Stop();
        _pcPreviewTimer.Start();
    }

    private static readonly HashSet<string> PictureKinds = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".ico", ".tif", ".tiff", ".jfif" };
    private static readonly HashSet<string> TextKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".csv", ".json", ".xml", ".html", ".htm", ".css", ".js", ".ts", ".cs", ".py", ".ps1", ".bat", ".cmd", ".ini",
        ".yaml", ".yml", ".toml", ".sql", ".c", ".cpp", ".h", ".java", ".go", ".rs", ".sh", ".reg", ".tsv", ".csproj", ".xaml", ".lua", ".gitignore",
    };

    /// <summary>
    /// One item: a picture as itself, a text file's first lines, anything else its large icon; then its name, kind,
    /// size and dates, and for a folder what it holds and its size, counted in the background. Several: how many and their size.
    /// </summary>
    private async void PcShowPreview()
    {
        if (_pc is not { } pc) return;
        _pcSizing?.Cancel();
        List<PcEntry> picked = PcPicked();
        StackPanel box = new() { Spacing = 6 };
        _pcPreview.Child = new ScrollViewer { Content = box, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        double width = Math.Round(300 * TextK) - 26;
        TextBlock Line(string text, bool muted = true, double size = 12.5) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = muted ? PadBrushes.Muted : PadBrushes.Text };
        if (picked.Count != 1)
        {
            Image icon = PcIcon(pc.Path.Length == 0 ? "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}" : pc.Path, 48);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            box.Children.Add(icon);
            box.Children.Add(Line(picked.Count == 0 ? PcFolderName(pc, pc.Path) : string.Format(Strings.Get("Selected"), picked.Count), false, 15));
            if (picked.Count > 1 && picked.Any(e => !e.IsFolder)) box.Children.Add(Line(PcFolder.Bytes(picked.Where(e => !e.IsFolder).Sum(e => e.Size))));
            box.Children.Add(Line(PcStatusLine(pc)));
            return;
        }
        PcEntry e = picked[0];
        string ext = Path.GetExtension(e.Name);
        if (!e.IsFolder && PictureKinds.Contains(ext))
        {
            BitmapImage picture = new() { DecodePixelWidth = (int)(width * _m.Scale), UriSource = new Uri(e.FullPath) };
            box.Children.Add(new Image { Source = picture, Stretch = Stretch.Uniform, MaxHeight = 320 * TextK, HorizontalAlignment = HorizontalAlignment.Left });
        }
        else if (!e.IsFolder && TextKinds.Contains(ext) && e.Size < 50 << 20)
        {
            string text = await Task.Run(() =>
            {
                try
                {
                    using StreamReader r = new(e.FullPath, detectEncodingFromByteOrderMarks: true);
                    char[] buffer = new char[4000];
                    int n = r.ReadBlock(buffer, 0, buffer.Length);
                    return new string(buffer, 0, n);
                }
                catch (Exception)
                {
                    return "";
                }
            });
            if (_pc != pc || PcPicked() is not [var still] || still != e) return;
            box.Children.Add(new Border
            {
                Background = new SolidColorBrush(PadColors.Field(0.06)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                MaxHeight = 300 * TextK,
                Child = new TextBlock { Text = text, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = PadBrushes.Text },
            });
        }
        else
        {
            Image icon = PcIcon(e.FullPath, 64);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            box.Children.Add(icon);
        }
        box.Children.Add(new Border { Height = 4 });
        box.Children.Add(Line(ShownName(e), false, 15));
        box.Children.Add(Line(TypeOf(e)));
        if (e.IsDrive)
        {
            box.Children.Add(Line($"{Strings.Get("FreeSpace")}: {PcFolder.Bytes(e.Free)}"));
            box.Children.Add(Line($"{Strings.Get("TotalSize")}: {PcFolder.Bytes(e.Size)}"));
            return;
        }
        if (!e.IsFolder) box.Children.Add(Line($"{Strings.Get("Size")}: {PcFolder.Bytes(e.Size)}"));
        box.Children.Add(Line($"{Strings.Get("Modified")}: {PcFolder.When(e.Modified)}"));
        if (e.Created != default) box.Children.Add(Line($"{Strings.Get("Created")}: {PcFolder.When(e.Created)}"));
        if (_pcProps.GetValueOrDefault(e.FullPath) is { Dimensions.Length: > 0 } props) box.Children.Add(Line($"{Strings.Get("Dimensions")}: {props.Dimensions}"));
        if (!e.IsFolder) return;
        // A folder's size, as its Properties count it: in the background, given up when another item is picked.
        TextBlock holds = Line(Strings.Get("Calculating"));
        box.Children.Add(holds);
        CancellationTokenSource cancel = new();
        _pcSizing = cancel;
        (long bytes, int files, int folders) = await Task.Run(() => FolderSize(e.FullPath, cancel.Token));
        if (cancel.IsCancellationRequested) return;
        holds.Text = string.Format(Strings.Get("FolderHolds"), files, folders) + "      " + PcFolder.Bytes(bytes);
    }

    private static string PcStatusLine(PcView pc)
    {
        int items = pc.Rows.Count(r => r.Entry != null);
        return items == 1 ? Strings.Get("OneItem") : string.Format(Strings.Get("Items"), items);
    }

    /// <summary>What a folder holds, counted as Properties counts it (hidden items too); stops when told, or after 20 seconds.</summary>
    private static (long Bytes, int Files, int Folders) FolderSize(string folder, CancellationToken stop)
    {
        long bytes = 0;
        int files = 0, folders = 0;
        long until = Environment.TickCount64 + 20_000;
        try
        {
            foreach (FileSystemInfo info in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
            {
                if (stop.IsCancellationRequested || Environment.TickCount64 > until) break;
                if (info is FileInfo f)
                {
                    files++;
                    bytes += f.Length;
                }
                else folders++;
            }
        }
        catch (Exception) { }
        return (bytes, files, folders);
    }
}
