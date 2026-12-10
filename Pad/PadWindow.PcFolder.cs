using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System.Numerics;
using PersonalApps;
using Windows.Foundation;
using Windows.System;

namespace Launchpad.Pad;

/// <summary>
/// A folder from the PC, opened inside Launchpad as Explorer's Details view lists it (Gu, 10 Dec 2026: "use
/// the same way as explorer displays folders and files, don't use the big icons"). Its tile opens the same
/// grey panel as Launchpad's folders, growing out of it; in it, one row per item: Windows' small icon and
/// the name, Date modified, Type and Size, in Windows' own words and formats. Column heads sort, kept per
/// folder; Downloads opens newest first in Explorer's date groups. The path above works as Explorer's
/// address bar, with a back arrow and Open in Explorer. One click opens, as everywhere in Launchpad: a file
/// with its usual app, a subfolder in the panel. Typing filters the folder, then its subfolders through
/// Everything. Nothing here moves, renames or deletes a file. The folder is read off the window thread and
/// watched only while it is open.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>The PC folder the panel shows, or null when it shows a Launchpad folder or nothing.</summary>
    private sealed class PcView
    {
        /// <summary>The folder's item on the grid: what _openFolder holds while it is open.</summary>
        public required string Id;
        /// <summary>The folder that was added: the path above starts there, and going up stops there.</summary>
        public required string Root;
        public required string Path;
        public required FolderData Data;
        public List<PcEntry> Entries = new();
        /// <summary>Matches in the subfolders while typing, found by Everything.</summary>
        public List<PcEntry> Deep = new();
        public Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase);
        public List<PcRowData> Rows = new();
        public PcSort By;
        public bool Down;
        public string Filter = "";
        /// <summary>Explorer's "Hide extensions for known file types", as Windows has it when the folder opens.</summary>
        public bool HideKnown = true;
        /// <summary>Raised by each reading and each letter typed: an answer for an older one is dropped.</summary>
        public int Version, FilterVersion;
        public FileSystemWatcher? Watcher;
        public Microsoft.UI.Dispatching.DispatcherQueueTimer? Again;
        /// <summary>The row chosen with the keys, or -1.</summary>
        public int Selected = -1;
    }

    private PcView? _pc;
    private Grid? _pcList;
    private readonly Grid _pcListHead = new() { Tag = "solid" };
    private readonly ScrollViewer _pcScrollList = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollMode = ScrollMode.Enabled,
        HorizontalScrollMode = ScrollMode.Disabled,
    };
    private readonly Grid _pcRowsHost = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _pcEmpty = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel _pcCrumbs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 0, Visibility = Visibility.Collapsed };
    private readonly Border _pcExplorer = new() { Width = 36, Height = 36, CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Tag = "solid", Visibility = Visibility.Collapsed };
    private readonly List<PcListRow> _pcPool = new();
    private readonly List<(Border Cell, TextBlock Text, FontIcon Arrow, PcSort? By)> _pcHeads = new();
    /// <summary>When the panel last went into another folder: a second click of a double-click there opens nothing.</summary>
    private long _pcMovedMs;

    private sealed class PcListRow
    {
        public required Grid Row;
        public required Border Highlight;
        public required Image Icon;
        public required TextBlock Name, Folder, Date, Type, Size;
        public required Grid GroupPart;
        public required TextBlock GroupText;
        public int Index = -1;
        public PcEntry? Entry;
    }

    private double PcRowH => Math.Round(32 * TextK);

    /// <summary>File Explorer's own glyph, for Open in Explorer in the menus and the panel's corner.</summary>
    private const string ExplorerGlyph = "";

    /// <summary>
    /// A column's text stands this far in from its edge, in the heads and in every row alike, so a head's
    /// highlight, which fills its column, has the text inside it as Explorer's do (Gu, 10 Dec 2026: the
    /// highlight began at the text, or far left of it for Name).
    /// </summary>
    private const double PcCellPad = 10;
    private double PcHeadH => Math.Round(34 * TextK);
    private const double PcCorner = 24, PcPadX = 12;

    /// <summary>Made once, the first time a PC folder opens.</summary>
    private Grid PcList()
    {
        if (_pcList != null) return _pcList;
        Grid list = new() { Padding = new Thickness(PcPadX, 6, PcPadX, 10), Background = new SolidColorBrush(Colors.Transparent), Tag = "solid" };
        // It slides sideways into another folder.
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(list, true);
        list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        list.RowDefinitions.Add(new RowDefinition());
        // Column heads, as Explorer's: a click sorts by that column, again the other way.
        AddHead("Name", PcSort.Name, 0, right: false);
        AddHead("FolderColumn", null, 1, right: false);
        AddHead("DateModified", PcSort.Date, 2, right: false);
        AddHead("TypeColumn", PcSort.Type, 3, right: false);
        AddHead("Size", PcSort.Size, 4, right: true);
        list.Children.Add(_pcListHead);
        Border line = new() { Height = 1, Background = new SolidColorBrush(PadColors.Line(0.16)), Margin = new Thickness(-2, 2, -2, 4) };
        Grid.SetRow(line, 1);
        list.Children.Add(line);
        _pcRowsHost.Children.Add(_pcEmpty);
        _pcScrollList.Content = _pcRowsHost;
        _pcScrollList.ViewChanged += (_, _) => FillPcList();
        Grid.SetRow(_pcScrollList, 2);
        list.Children.Add(_pcScrollList);
        // Empty space in the panel: Open in Explorer.
        list.RightTapped += (_, e) =>
        {
            if (e.Handled || _pc == null) return;
            e.Handled = true;
            MenuFlyout menu = new();
            menu.Items.Add(Entry("OpenInExplorer", ExplorerGlyph, () => PcExplorer(_pc.Path)));
            ShowMenu(menu, _stage, e.GetPosition(_stage));
        };
        _pcExplorer.Background = new SolidColorBrush(Colors.Transparent);
        _pcExplorer.Child = new FontIcon { Glyph = ExplorerGlyph, FontSize = 16, Foreground = new SolidColorBrush(PadColors.Text) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_pcExplorer, Strings.Get("OpenInExplorer"));
        ToolTipService.SetToolTip(_pcExplorer, Strings.Get("OpenInExplorer"));
        _pcExplorer.PointerEntered += (_, _) => _pcExplorer.Background = new SolidColorBrush(PadColors.Hover);
        _pcExplorer.PointerExited += (_, _) => _pcExplorer.Background = new SolidColorBrush(Colors.Transparent);
        _pcExplorer.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (_pc != null) PcExplorer(_pc.Path);
        };
        _pcList = list;
        return list;

        void AddHead(string word, PcSort? by, int column, bool right)
        {
            TextBlock text = new() { FontSize = 12.5, Foreground = new SolidColorBrush(PadColors.Muted), VerticalAlignment = VerticalAlignment.Center };
            FontIcon arrow = new() { FontSize = 8, Foreground = new SolidColorBrush(PadColors.Muted), Margin = new Thickness(6, 2, 0, 0), Visibility = Visibility.Collapsed };
            StackPanel inside = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            inside.Children.Add(text);
            inside.Children.Add(arrow);
            Border cell = new() { Child = inside, Background = new SolidColorBrush(Colors.Transparent), Tag = "solid", CornerRadius = new CornerRadius(6), Padding = new Thickness(PcCellPad - 1, 0, right ? 11 : PcCellPad - 1, 0), Margin = new Thickness(1, 3, 1, 3) };
            Grid.SetColumn(cell, column);
            if (by is { } sort)
            {
                cell.PointerEntered += (_, _) => cell.Background = new SolidColorBrush(PadColors.Hover);
                cell.PointerExited += (_, _) => cell.Background = new SolidColorBrush(Colors.Transparent);
                cell.PointerPressed += (_, e) =>
                {
                    e.Handled = true;
                    if (!SecondOfDoubleClick(e)) PcSortBy(sort);
                };
            }
            _pcListHead.Children.Add(cell);
            _pcHeads.Add((cell, text, arrow, by));
            text.Tag = word;
        }
    }

    /// <summary>The columns' widths, the same for the heads and every row: Folder only while typing.</summary>
    private void PcColumns(Grid grid)
    {
        double k = TextK;
        double[] widths = { -1, _pc?.Filter.Length > 0 ? 170 * k : 0, 170 * k, 230 * k, 104 * k };
        while (grid.ColumnDefinitions.Count < widths.Length) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < widths.Length; i++)
        {
            GridLength width = widths[i] < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[i]);
            if (grid.ColumnDefinitions[i].Width != width) grid.ColumnDefinitions[i].Width = width;
        }
    }

    /// <summary>A PC folder's tile was clicked: it is read, then opens in the panel; one that refuses or is gone says so.</summary>
    private async void OpenPcFolder(Item item)
    {
        string root = item.Path!;
        Steps.Note("pc folder");
        // From the search results: they go, so what is typed next filters the folder.
        if (_search.Text.Length > 0) _search.Text = "";
        (List<PcEntry>? entries, Dictionary<string, string>? types, Exception? error) = await ReadPc(root);
        if (!IsOpen || _closing) return;
        if (entries == null)
        {
            PcRefused(error, root, item);
            return;
        }
        if (_openFolder != null) CloseFolder(animate: false);
        (PcSort by, bool down) = PcSortOf(root);
        _pc = new PcView
        {
            Id = item.Id,
            Root = root,
            Path = root,
            Data = new FolderData { Name = item.Name },
            Entries = entries,
            Types = types!,
            By = by,
            Down = down,
            HideKnown = PcFolder.HidesExtensions(),
        };
        _pcMovedMs = Environment.TickCount64;
        PcRows();
        _pcScrollList.ChangeView(null, 0, null, true);
        OpenFolder(item.Id);
        PcWatch();
    }

    /// <summary>A folder's items and their type names, off the window thread; or what went wrong.</summary>
    private static async Task<(List<PcEntry>? Entries, Dictionary<string, string>? Types, Exception? Error)> ReadPc(string path)
    {
        try
        {
            List<PcEntry> entries = await Task.Run(() => PcFolder.Read(path));
            Dictionary<string, string> types = await PcTypes(entries, null);
            return (entries, types, null);
        }
        catch (Exception e)
        {
            return (null, null, e);
        }
    }

    /// <summary>Windows' type names for the kinds of item not yet known, on the shell's own thread (the shell needs it).</summary>
    private static async Task<Dictionary<string, string>> PcTypes(IEnumerable<PcEntry> entries, Dictionary<string, string>? known)
    {
        Dictionary<string, string> types = known != null ? new(known, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
        List<string> wanted = entries.Select(TypeKey).Distinct(StringComparer.OrdinalIgnoreCase).Where(k => !types.ContainsKey(k)).ToList();
        if (wanted.Count == 0) return types;
        // With each kind, whether Windows knows it ("?.pdf": "1"), for the names Explorer shows without their extension.
        Dictionary<string, string> found = await ShellThread.Run(() =>
        {
            Dictionary<string, string> named = new(StringComparer.OrdinalIgnoreCase);
            foreach (string k in wanted)
            {
                named[k] = Icons.TypeName(k == "<folder>" ? "" : k, k == "<folder>");
                if (k != "<folder>") named["?" + k] = PcFolder.Known(k) ? "1" : "0";
            }
            return named;
        });
        foreach ((string k, string v) in found) types[k] = v;
        return types;
    }

    private static string TypeKey(PcEntry e) => e.IsFolder ? "<folder>" : System.IO.Path.GetExtension(e.Name).ToLowerInvariant();

    private string TypeOf(PcEntry e) => _pc?.Types.GetValueOrDefault(TypeKey(e)) ?? "";

    /// <summary>A folder that refuses: "No access", with Open in Explorer (which may ask Windows for rights); one that is gone: as a faded item.</summary>
    private void PcRefused(Exception? error, string path, Item? item)
    {
        ThisApp.Log($"pc folder: {error?.GetType().Name} {error?.Message}");
        if (error is UnauthorizedAccessException) ShowToast(Strings.Get("NoAccess"), Strings.Get("OpenInExplorer"), () => PcExplorer(path));
        else if (item != null) NotThere(item);
        else ShowToast(Strings.Get("NotFound"));
    }

    /// <summary>The order a folder was last left in, or Explorer's first one for it.</summary>
    private (PcSort By, bool Down) PcSortOf(string path)
    {
        if (_board.Layout.Sorts.TryGetValue(SortKey(path), out string? kept))
        {
            bool down = kept.EndsWith('-');
            PcSort by = kept.TrimEnd('-') switch { "date" => PcSort.Date, "type" => PcSort.Type, "size" => PcSort.Size, _ => PcSort.Name };
            return (by, down);
        }
        return PcFolder.Usual(path);
    }

    private static string SortKey(string path) => path.TrimEnd('\\').ToLowerInvariant();

    /// <summary>A column head clicked: sorted by it, or the other way if it already was. Dates start newest first, as in Explorer.</summary>
    private void PcSortBy(PcSort by)
    {
        if (_pc is not { } pc) return;
        Steps.Note("pc folder sorted");
        if (pc.By == by) pc.Down = !pc.Down;
        else
        {
            pc.By = by;
            pc.Down = by == PcSort.Date;
        }
        string word = by switch { PcSort.Date => "date", PcSort.Type => "type", PcSort.Size => "size", _ => "name" };
        _board.Layout.Sorts[SortKey(pc.Path)] = word + (pc.Down ? "-" : "");
        _board.Save();
        pc.Selected = -1;
        PcRows();
        LayoutFolder();
    }

    /// <summary>The rows from the items, the order and what is typed.</summary>
    private void PcRows()
    {
        if (_pc is not { } pc) return;
        if (pc.Filter.Length == 0)
        {
            pc.Rows = PcFolder.Rows(pc.Entries, pc.By, pc.Down, TypeOf, PcFolder.IsDownloads(pc.Path), DateTime.Now);
            return;
        }
        // Typing: this folder's matches in its order, then those in its subfolders, as Explorer's search results.
        List<PcEntry> own = pc.Entries.Where(e => e.Name.Contains(pc.Filter, StringComparison.OrdinalIgnoreCase)).ToList();
        pc.Rows = PcFolder.Rows(own, pc.By, pc.Down, TypeOf, groups: false, DateTime.Now);
        HashSet<string> listed = new(own.Select(e => e.FullPath), StringComparer.OrdinalIgnoreCase);
        pc.Rows.AddRange(pc.Deep.Where(e => !listed.Contains(e.FullPath)).Select(e => new PcRowData(null, e)));
    }

    /// <summary>The panel's size and place for a PC folder, the path above it, and the rows in view. Called from LayoutFolder.</summary>
    private void LayoutPc()
    {
        if (_pc is not { } pc) return;
        Grid list = PcList();
        if (_folderPanel.Child != list) _folderPanel.Child = list;
        _folderPanel.CornerRadius = new CornerRadius(PcCorner);
        _folderName.Visibility = Visibility.Collapsed;
        _pcCrumbs.Visibility = Visibility.Visible;
        _pcExplorer.Visibility = Visibility.Visible;
        PcColumns(_pcListHead);
        foreach (PcListRow slot in _pcPool) PcColumns(slot.Row);
        foreach ((Border cell, TextBlock text, FontIcon arrow, PcSort? by) in _pcHeads)
        {
            text.Text = Strings.Get((string)text.Tag);
            bool sorted = by == pc.By && pc.Filter.Length == 0;
            arrow.Glyph = pc.Down ? "" : "";
            arrow.Visibility = sorted ? Visibility.Visible : Visibility.Collapsed;
            cell.Visibility = by == null && pc.Filter.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        _pcListHead.Height = PcHeadH;
        double rowH = PcRowH;
        int count = pc.Rows.Count;
        _pcEmpty.Text = Strings.Get(pc.Filter.Length > 0 ? "NoResults" : "FolderIsEmpty");
        _pcEmpty.Foreground = new SolidColorBrush(PadColors.Muted);
        _pcEmpty.Margin = new Thickness(0, (rowH - 18 * TextK) / 2, 0, 0);
        _pcEmpty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _pcRowsHost.Height = Math.Max(1, count) * rowH;
        double width = Math.Min(1040 * TextK, _m.W * 0.92);
        double most = Math.Max(rowH * 4, _m.H * 0.7 - PcHeadH - 24);
        double listHeight = Math.Min(Math.Max(1, count) * rowH, most);
        _pcScrollList.Height = listHeight;
        double panelHeight = 6 + PcHeadH + 7 + listHeight + 10;
        double top = Math.Max(FolderNameHeight + 12 + _m.SearchTop + _m.SearchRow, (_m.H - panelHeight) / 2);
        _folderPanel.Margin = new Thickness((_m.W - width) / 2, top, 0, 0);
        _folderPanel.Width = width;
        _folderPanel.Height = panelHeight;
        _folderPanelRect = new Rect((_m.W - width) / 2, top, width, panelHeight);
        // The path spans the panel's width: Open in Explorer sits at its right end.
        _folderNameRow.Height = FolderNameHeight;
        _folderNameRow.Width = width;
        _folderNameRow.MaxWidth = width;
        _folderNameRow.Margin = new Thickness(0, top - FolderNameHeight - 10, 0, 0);
        _pcCrumbs.MaxWidth = width - 2 * 48;
        PcCrumbs();
        FillPcList();
    }

    /// <summary>Back to how a Launchpad folder's panel looks. Called from LayoutFolder.</summary>
    private void LayoutLaunchpadFolder()
    {
        if (_folderInside != null && _folderPanel.Child != _folderInside) _folderPanel.Child = _folderInside;
        _folderPanel.CornerRadius = new CornerRadius(FolderCorner);
        _folderName.Visibility = Visibility.Visible;
        _pcCrumbs.Visibility = Visibility.Collapsed;
        _pcExplorer.Visibility = Visibility.Collapsed;
        _folderNameRow.Width = double.NaN;
        _folderNameRow.MaxWidth = 900;
    }

    /// <summary>
    /// The path above the panel, as Explorer's address bar: each part opens that folder, from the added one
    /// down; the back arrow before it inside a subfolder. A deep path shows its first part, "…", and the last two.
    /// </summary>
    private void PcCrumbs()
    {
        if (_pc is not { } pc) return;
        _pcCrumbs.Children.Clear();
        List<string> chain = new() { pc.Path };
        for (string p = pc.Path; !SamePath(p, pc.Root) && System.IO.Path.GetDirectoryName(p) is { } up && up.Length > 0; p = up) chain.Insert(0, up);
        if (!SamePath(chain[0], pc.Root)) chain = new() { pc.Path };
        if (chain.Count > 1)
        {
            Border back = Clickable(new FontIcon { Glyph = "", FontSize = 18, Foreground = new SolidColorBrush(PadColors.Text) }, PcUp);
            back.Margin = new Thickness(0, 0, 14, 0);
            ToolTipService.SetToolTip(back, Strings.Get("Back"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(back, Strings.Get("Back"));
            _pcCrumbs.Children.Add(back);
        }
        List<string?> shown = chain.Count > 4 ? new List<string?> { chain[0], null, chain[^2], chain[^1] } : chain.Cast<string?>().ToList();
        for (int i = 0; i < shown.Count; i++)
        {
            if (i > 0)
            {
                TextBlock between = Word("›", muted: true);
                between.Margin = new Thickness(10, 0, 10, 0);
                _pcCrumbs.Children.Add(between);
            }
            if (shown[i] is not { } path)
            {
                _pcCrumbs.Children.Add(Word("…", muted: true));
                continue;
            }
            string name = SamePath(path, pc.Root) ? pc.Data.Name : System.IO.Path.GetFileName(path.TrimEnd('\\'));
            if (name.Length == 0) name = path;
            bool last = i == shown.Count - 1;
            TextBlock word = Word(name, muted: !last);
            word.TextTrimming = TextTrimming.CharacterEllipsis;
            word.MaxWidth = 420;
            _pcCrumbs.Children.Add(last ? word : Clickable(word, () => PcGo(path, deeper: false)));
        }

        TextBlock Word(string text, bool muted) => new()
        {
            Text = text,
            FontSize = 26,
            FontWeight = FontWeights.Light,
            Foreground = new SolidColorBrush(muted ? PadColors.Muted : PadColors.Text),
            VerticalAlignment = VerticalAlignment.Center,
        };

        Border Clickable(FrameworkElement inside, Action run)
        {
            Border b = new() { Child = inside, Background = new SolidColorBrush(Colors.Transparent), Tag = "solid", CornerRadius = new CornerRadius(6), Padding = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            b.PointerEntered += (_, _) => b.Background = new SolidColorBrush(PadColors.Hover);
            b.PointerExited += (_, _) => b.Background = new SolidColorBrush(Colors.Transparent);
            b.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                if (!SecondOfDoubleClick(e)) run();
            };
            return b;
        }
    }

    private static bool SamePath(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Puts the rows in view, and some above and below, into the rows made for them: a folder can list a thousand items.</summary>
    private void FillPcList()
    {
        if (_pc is not { } pc || _pcList == null) return;
        double rowH = PcRowH;
        int count = pc.Rows.Count;
        int size = Math.Min(count, Math.Max(40, 2 * (int)Math.Ceiling(_m.H / rowH)));
        int first = 0;
        if (count > size)
        {
            int spare = Math.Max(0, (size - (int)(_pcScrollList.ViewportHeight / rowH)) / 2);
            first = Math.Clamp((int)(_pcScrollList.VerticalOffset / rowH) - spare, 0, count - size);
        }
        while (_pcPool.Count < size) NewPcListRow();
        HashSet<string> wanted = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _pcPool.Count; i++)
        {
            PcListRow slot = _pcPool[i];
            if (i >= size)
            {
                slot.Row.Visibility = Visibility.Collapsed;
                slot.Index = -1;
                slot.Entry = null;
                continue;
            }
            int index = first + ((i - first) % size + size) % size;
            FillPcListRow(slot, index, pc.Rows[index]);
            if (slot.Icon.Tag is string key) wanted.Add(key);
        }
        lock (_iconsAsked) _listIconsWanted = wanted;
    }

    private void FillPcListRow(PcListRow slot, int index, PcRowData data)
    {
        if (slot.Row.Height != PcRowH) slot.Row.Height = PcRowH;
        slot.Index = index;
        slot.Row.Margin = new Thickness(0, index * PcRowH, 0, 0);
        slot.Row.Visibility = Visibility.Visible;
        slot.Entry = data.Entry;
        bool group = data.Group != null;
        slot.GroupPart.Visibility = group ? Visibility.Visible : Visibility.Collapsed;
        foreach (UIElement part in new UIElement[] { slot.Icon, slot.Name, slot.Folder, slot.Date, slot.Type, slot.Size }) part.Visibility = group ? Visibility.Collapsed : Visibility.Visible;
        slot.Highlight.Background = !group && index == _pc?.Selected ? new SolidColorBrush(PadColors.Selected) : null;
        if (group)
        {
            slot.GroupText.Text = Strings.Get(data.Group!);
            slot.Icon.Tag = null;
            return;
        }
        PcEntry e = data.Entry!;
        slot.Name.Text = _pc is { } shown ? PcFolder.Shown(e, shown.HideKnown, ext => shown.Types.GetValueOrDefault("?" + ext.ToLowerInvariant()) == "1") : e.Name;
        slot.Folder.Text = _pc is { } pc && pc.Filter.Length > 0 ? RelativeFolder(pc, e) : "";
        slot.Date.Text = PcFolder.When(e.Modified);
        slot.Type.Text = TypeOf(e);
        slot.Size.Text = PcFolder.SizeText(e);
        LoadFileIcon(e.FullPath, e.Name, e.IsFolder, slot.Icon);
    }

    /// <summary>Where a match is, from the folder shown: its own name for its own items, "Projects\Notes" for one further in.</summary>
    private static string RelativeFolder(PcView pc, PcEntry e)
    {
        if (SamePath(e.Folder, pc.Path)) return SamePath(pc.Path, pc.Root) ? pc.Data.Name : System.IO.Path.GetFileName(pc.Path.TrimEnd('\\'));
        string relative = System.IO.Path.GetRelativePath(pc.Path, e.Folder);
        return relative.StartsWith("..") ? e.Folder : relative;
    }

    private void NewPcListRow()
    {
        Grid row = new() { Height = PcRowH, VerticalAlignment = VerticalAlignment.Top, Tag = "solid", Background = new SolidColorBrush(Colors.Transparent) };
        PcColumns(row);
        Border highlight = new() { CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 1, 0, 1) };
        Grid.SetColumnSpan(highlight, 5);
        row.Children.Add(highlight);
        double icon = Math.Round(16 * TextK);
        Grid name = new() { ColumnSpacing = 10, Padding = new Thickness(PcCellPad, 0, 8, 0) };
        name.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(icon) });
        name.ColumnDefinitions.Add(new ColumnDefinition());
        Image image = new() { Width = icon, Height = icon, VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(image);
        TextBlock title = Cell(14, PadColors.Text);
        title.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(title, 1);
        name.Children.Add(title);
        row.Children.Add(name);
        TextBlock folder = Cell(13, PadColors.Muted), date = Cell(13, PadColors.Muted), type = Cell(13, PadColors.Muted), size = Cell(13, PadColors.Muted);
        size.HorizontalAlignment = HorizontalAlignment.Right;
        size.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(folder, 1);
        Grid.SetColumn(date, 2);
        Grid.SetColumn(type, 3);
        Grid.SetColumn(size, 4);
        row.Children.Add(folder);
        row.Children.Add(date);
        row.Children.Add(type);
        row.Children.Add(size);
        // A date group's line, as Explorer's: its name and a line across.
        Grid group = new() { ColumnSpacing = 12, Padding = new Thickness(PcCellPad, 0, 4, 0), Visibility = Visibility.Collapsed };
        group.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        group.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock groupText = Cell(13, PadColors.Text);
        groupText.Margin = new Thickness(0);
        group.Children.Add(groupText);
        Border groupLine = new() { Height = 1, Background = new SolidColorBrush(PadColors.Line(0.16)), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(groupLine, 1);
        group.Children.Add(groupLine);
        Grid.SetColumnSpan(group, 5);
        row.Children.Add(group);
        PcListRow slot = new() { Row = row, Highlight = highlight, Icon = image, Name = title, Folder = folder, Date = date, Type = type, Size = size, GroupPart = group, GroupText = groupText };
        row.PointerEntered += (_, _) =>
        {
            if (slot.Entry != null && slot.Index != _pc?.Selected) highlight.Background = new SolidColorBrush(PadColors.Hover);
        };
        row.PointerExited += (_, _) =>
        {
            if (slot.Index != _pc?.Selected) highlight.Background = null;
        };
        row.PointerPressed += (_, e) => e.Handled = true;
        row.Tapped += (_, e) =>
        {
            e.Handled = true;
            // The second click of a double-click, in the folder just opened by the first: nothing.
            if (Environment.TickCount64 - _pcMovedMs < GetDoubleClickTime()) return;
            if (slot.Entry is { } entry) PcOpen(entry);
        };
        row.DoubleTapped += (_, e) => e.Handled = true;
        row.RightTapped += (_, e) =>
        {
            e.Handled = true;
            if (slot.Entry is { } entry) PcRowMenu(entry, row, e.GetPosition(row));
        };
        _pcRowsHost.Children.Add(row);
        _pcPool.Add(slot);

        TextBlock Cell(double size, Windows.UI.Color color) => new()
        {
            FontSize = size,
            Foreground = new SolidColorBrush(color),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(PcCellPad, 0, 8, 0),
        };
    }

    /// <summary>A row clicked: a file opens with its usual app and Launchpad closes; a folder opens in the panel.</summary>
    private void PcOpen(PcEntry e)
    {
        if (e.IsFolder)
        {
            PcGo(e.FullPath, deeper: true);
            return;
        }
        Steps.Note("open a pc folder's file");
        Apps.Launch("path:" + e.FullPath, null, admin: false);
        Usage.Opened(e.FullPath, _search.Text);
        Everything.CountRun(e.FullPath);
        Close(returnFocus: false);
    }

    private void PcExplorer(string path)
    {
        Steps.Note("pc folder in explorer");
        Apps.Launch("path:" + path, null, admin: false);
        Close(returnFocus: false);
    }

    /// <summary>A row's menu: This PC's (Open, Open location, Copy path, Add to Launchpad); a folder opens in Explorer instead of its location.</summary>
    private void PcRowMenu(PcEntry e, FrameworkElement row, Point where)
    {
        MenuFlyout menu = new();
        menu.Items.Add(Entry("Open", Glyphs.Open, () => PcOpen(e)));
        if (e.IsFolder) menu.Items.Add(Entry("OpenInExplorer", ExplorerGlyph, () => PcExplorer(e.FullPath)));
        else menu.Items.Add(Entry("OpenLocation", "", () =>
        {
            Apps.ShowInFolder(e.FullPath);
            Close(returnFocus: false);
        }));
        menu.Items.Add(Entry("CopyPath", Glyphs.Copy, () =>
        {
            Windows.ApplicationModel.DataTransfer.DataPackage data = new();
            data.SetText(e.FullPath);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            ShowToast(Strings.Get("Copied"));
        }));
        menu.Items.Add(Entry("AddToLaunchpad", Glyphs.Add, () =>
        {
            AddPath(e.FullPath);
            ShowToast(Strings.Get("AddedToLaunchpad"));
        }));
        // On the stage, as the empty space's menu, so it takes the Launchpad's theme.
        ShowMenu(menu, _stage, row.TransformToVisual(_stage).TransformPoint(where));
    }

    /// <summary>Another folder in the panel: deeper slides in from the right, going up from the left. What was typed is cleared.</summary>
    private async void PcGo(string path, bool deeper)
    {
        if (_pc is not { } pc) return;
        Steps.Note(deeper ? "pc subfolder" : "pc folder up");
        // The folder left isn't watched any more: a change there would be read into this one.
        pc.Watcher?.Dispose();
        pc.Watcher = null;
        pc.Again?.Stop();
        int version = ++pc.Version;
        (List<PcEntry>? entries, Dictionary<string, string>? types, Exception? error) = await ReadPc(path);
        if (_pc != pc || pc.Version != version) return;
        if (entries == null)
        {
            PcRefused(error, path, null);
            return;
        }
        pc.Path = path;
        pc.Entries = entries;
        pc.Types = types!;
        pc.Deep = new();
        pc.Selected = -1;
        (pc.By, pc.Down) = PcSortOf(path);
        _pcMovedMs = Environment.TickCount64;
        if (_search.Text.Length > 0) _search.Text = "";
        pc.Filter = "";
        PcRows();
        _pcScrollList.ChangeView(null, 0, null, true);
        LayoutFolder();
        if (_pcList != null)
        {
            Motion2.SlideFrom(_pcList, new Vector2(deeper ? 40 : -40, 0));
            Motion2.Fade(_pcList, 0, 0);
            Motion2.Fade(_pcList, 1, 180);
        }
        PcWatch();
    }

    /// <summary>Up one folder: the back arrow, Backspace or the mouse's back button. Never above the folder that was added.</summary>
    private void PcUp()
    {
        if (_pc is not { } pc || SamePath(pc.Path, pc.Root)) return;
        if (System.IO.Path.GetDirectoryName(pc.Path.TrimEnd('\\')) is { Length: > 0 } up) PcGo(up, deeper: false);
    }

    /// <summary>
    /// Typing while a PC folder is open: its own items whose names hold the text, at once, then the matches
    /// in its subfolders from Everything (when it runs), each with its folder. The search field shows while
    /// there is text, as over the grid.
    /// </summary>
    private async void PcFilter(string text)
    {
        if (_pc is not { } pc) return;
        string filter = text.Trim();
        bool typing = text.Length > 0;
        _searchBox.IsHitTestVisible = typing;
        Motion2.Fade(_searchBox, typing ? 1 : 0, 120);
        int version = ++pc.FilterVersion;
        if (filter != pc.Filter)
        {
            pc.Filter = filter;
            pc.Deep = new();
            pc.Selected = filter.Length > 0 ? 0 : -1;
            PcRows();
            if (pc.Rows.Count == 0) pc.Selected = -1;
            _pcScrollList.ChangeView(null, 0, null, true);
            LayoutFolder();
        }
        if (filter.Length == 0 || !Everything.IsRunning) return;
        string words = string.Join(' ', filter.Replace("\"", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => $"\"{w}\""));
        string root = pc.Path.TrimEnd('\\');
        List<Hit>? hits = await Everything.QueryAsync($"\"{root}\\\" {words}", Everything.SortName, 300, () => _pc != pc || pc.FilterVersion != version);
        if (hits == null || _pc != pc || pc.FilterVersion != version) return;
        List<PcEntry> deep = await Task.Run(() => hits.Select(h => DeepEntry(h, root)).OfType<PcEntry>().Take(200).ToList());
        if (_pc != pc || pc.FilterVersion != version) return;
        pc.Types = await PcTypes(deep, pc.Types);
        if (_pc != pc || pc.FilterVersion != version) return;
        pc.Deep = deep;
        PcRows();
        if (pc.Selected < 0 && pc.Rows.Count > 0) pc.Selected = 0;
        LayoutFolder();
    }

    /// <summary>
    /// A match from Everything as a row: inside a subfolder (this folder's own are listed already), not hidden
    /// or a system file, not under a folder whose name starts with a dot (.git), nor a file no one opens.
    /// </summary>
    private static PcEntry? DeepEntry(Hit h, string root)
    {
        try
        {
            if (string.Equals(h.Folder.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase)) return null;
            string full = h.FullPath;
            string relative = System.IO.Path.GetRelativePath(root, full);
            if (relative.StartsWith("..") || relative.Split('\\').Any(s => s.StartsWith('.'))) return null;
            if (Places.Never(full, h.IsFolder)) return null;
            FileSystemInfo info = h.IsFolder ? new DirectoryInfo(full) : new FileInfo(full);
            if (!info.Exists || (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return null;
            return new PcEntry(h.Name, full, h.IsFolder, info.LastWriteTime, info is FileInfo f ? f.Length : 0);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The keys while a PC folder is open: Up and Down choose a row, Enter opens it (Ctrl+Enter shows it in Explorer), Backspace goes up. True when used.</summary>
    private bool PcKey(VirtualKey key, bool ctrl)
    {
        if (_pc is not { } pc) return false;
        switch (key)
        {
            case VirtualKey.Up:
            case VirtualKey.Down:
                PcChoose(key == VirtualKey.Down ? 1 : -1);
                return true;
            case VirtualKey.PageUp:
            case VirtualKey.PageDown:
                _pcScrollList.ChangeView(null, _pcScrollList.VerticalOffset + (key == VirtualKey.PageDown ? 1 : -1) * _pcScrollList.ViewportHeight, null);
                return true;
            case VirtualKey.Left:
            case VirtualKey.Right:
                return true;
            case VirtualKey.Enter:
                int at = pc.Selected >= 0 ? pc.Selected : pc.Rows.FindIndex(r => r.Entry != null);
                if (at >= 0 && at < pc.Rows.Count && pc.Rows[at].Entry is { } entry)
                {
                    if (ctrl)
                    {
                        Apps.ShowInFolder(entry.FullPath);
                        Close(returnFocus: false);
                    }
                    else PcOpen(entry);
                }
                return true;
            case VirtualKey.Back:
                if (_search.Text.Length > 0) return false;
                PcUp();
                return true;
        }
        return false;
    }

    /// <summary>The next or previous item row (group lines are passed over), scrolled into view.</summary>
    private void PcChoose(int step)
    {
        if (_pc is not { } pc || pc.Rows.Count == 0) return;
        int at = pc.Selected;
        do at += step;
        while (at >= 0 && at < pc.Rows.Count && pc.Rows[at].Entry == null);
        if (at < 0 || at >= pc.Rows.Count)
        {
            if (pc.Selected >= 0) return;
            at = pc.Rows.FindIndex(r => r.Entry != null);
            if (at < 0) return;
        }
        pc.Selected = at;
        double rowH = PcRowH, top = at * rowH;
        // The group line above the first item comes into view with it.
        if (top - rowH < _pcScrollList.VerticalOffset) _pcScrollList.ChangeView(null, Math.Max(0, top - rowH), null, true);
        else if (top + rowH > _pcScrollList.VerticalOffset + _pcScrollList.ViewportHeight) _pcScrollList.ChangeView(null, top + rowH - _pcScrollList.ViewportHeight, null, true);
        foreach (PcListRow slot in _pcPool) slot.Highlight.Background = slot.Entry != null && slot.Index == at ? new SolidColorBrush(PadColors.Selected) : null;
    }

    /// <summary>
    /// The folder shown is watched while it is open, so a download that finishes or a file that goes shows
    /// within a second (read again 0.4 s after the last change); nothing watches it once it is closed.
    /// </summary>
    private void PcWatch()
    {
        if (_pc is not { } pc) return;
        pc.Watcher?.Dispose();
        pc.Watcher = null;
        try
        {
            FileSystemWatcher watcher = new(pc.Path)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes,
            };
            string watched = pc.Path;
            void Changed(object? _, FileSystemEventArgs __) => DispatcherQueue.TryEnqueue(() => PcChanged(pc, watched));
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Changed += Changed;
            watcher.Renamed += (s, e) => Changed(s, e);
            watcher.EnableRaisingEvents = true;
            pc.Watcher = watcher;
        }
        catch (Exception e)
        {
            // A network folder or one that refuses watching: it is read again only when opened again.
            ThisApp.Log($"pc folder watch: {e.Message}");
        }
    }

    private void PcChanged(PcView pc, string watched)
    {
        if (_pc != pc || !SamePath(pc.Path, watched)) return;
        if (pc.Again == null)
        {
            pc.Again = DispatcherQueue.CreateTimer();
            pc.Again.Interval = TimeSpan.FromMilliseconds(400);
            pc.Again.IsRepeating = false;
            pc.Again.Tick += async (_, _) =>
            {
                if (_pc != pc) return;
                int version = ++pc.Version;
                string path = pc.Path;
                (List<PcEntry>? entries, Dictionary<string, string>? types, _) = await ReadPc(path);
                if (_pc != pc || pc.Version != version || entries == null || !SamePath(pc.Path, path)) return;
                pc.Entries = entries;
                pc.Types = types!;
                PcRows();
                pc.Selected = Math.Min(pc.Selected, pc.Rows.Count - 1);
                LayoutFolder();
            };
        }
        // At most every 0.4 s while a download keeps writing, not only once it stops.
        if (!pc.Again.IsRunning) pc.Again.Start();
    }

    /// <summary>The panel closes: the watching stops, and what was typed to filter goes.</summary>
    private void PcClosed()
    {
        if (_pc is not { } pc) return;
        pc.Watcher?.Dispose();
        pc.Again?.Stop();
        _pc = null;
        lock (_iconsAsked) _listIconsWanted = new(StringComparer.OrdinalIgnoreCase);
        if (_search.Text.Length > 0) _search.Text = "";
    }

    /// <summary>The mouse's back button over the panel goes up, as in Explorer.</summary>
    private void OnPcBackButton(object sender, PointerRoutedEventArgs e)
    {
        if (_pc == null || !e.GetCurrentPoint(_root).Properties.IsXButton1Pressed) return;
        e.Handled = true;
        PcUp();
    }
}
