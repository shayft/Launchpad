using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Numerics;
using PersonalApps;
using Windows.Foundation;
using Windows.System;

namespace Launchpad.Pad;

/// <summary>
/// A folder from the PC, opened inside Launchpad as Explorer shows it (Gu, 10 Dec 2026: "use the same way as explorer
/// displays folders and files", then "build all the functions now"). Its tile opens the grey folder panel, which holds
/// what an Explorer window holds: tabs, an address bar with back, forward and up, a command bar, a navigation pane,
/// the Details list (Windows' small icons, names, dates, types and sizes in its own words and formats), a preview
/// pane and a status bar (see .PcChrome); and Explorer's commands, menus and keys (see .PcCommands) and dragging
/// (see .PcDrag). One click picks and a double-click opens, as in Explorer (Gu, 11 Dec 2026); Ctrl and Shift pick several. Typing filters the folder,
/// then its subfolders through Everything. The folder is read off the window thread and watched only while shown.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>One tab: the folder it shows ("" for This PC), where it has been and can go back to, and what is picked in it.</summary>
    private sealed class PcTab
    {
        public required string Path;
        public readonly List<string> Back = new(), Forward = new();
        public List<PcEntry> Entries = new();
        public readonly HashSet<string> Picked = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>The row the keys are on; -1 for none.</summary>
        public int Current = -1;
        /// <summary>
        /// The item a Shift+click range starts from, by its path, or null: kept as a row number it pointed past the end
        /// of a shorter list after going into another folder or typing, and Shift+click failed.
        /// </summary>
        public string? Anchor;
        public PcSort By;
        public bool Down;
        public PcGroup GroupBy;
        /// <summary>How many rows it shows (typing aside): the panel is as tall as its tallest tab, so it doesn't change size between tabs (Gu, 12 Dec 2026).</summary>
        public int Rows;
    }

    /// <summary>The PC folder the panel shows, or null when it shows a Launchpad folder or nothing.</summary>
    private sealed class PcView
    {
        /// <summary>The folder's item on the grid: what _openFolder holds while it is open.</summary>
        public required string Id;
        /// <summary>The folder that was added, whose tile opened the panel.</summary>
        public required string Root;
        public required FolderData Data;
        public readonly List<PcTab> Tabs = new();
        public int TabIndex;
        public PcTab Tab => Tabs[TabIndex];
        public string Path => Tab.Path;
        public List<PcEntry> Entries => Tab.Entries;
        /// <summary>Matches in the subfolders while typing, found by Everything.</summary>
        public List<PcEntry> Deep = new();
        public Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase);
        public List<PcRowData> Rows = new();
        /// <summary>The tab <see cref="Rows"/> were made for, so the keys' row can follow its item when they are made again.</summary>
        public PcTab? RowsTab;
        public string Filter = "";
        /// <summary>Raised by each reading and each letter typed: an answer for an older one is dropped.</summary>
        public int Version, FilterVersion;
        public FileSystemWatcher? Watcher;
        public Microsoft.UI.Dispatching.DispatcherQueueTimer? Again;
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
    private readonly Grid _pcRowsHost = new() { VerticalAlignment = VerticalAlignment.Top, Background = PadBrushes.Clear };
    private readonly TextBlock _pcEmpty = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    private readonly List<PcListRow> _pcPool = new();
    private readonly List<(Border Cell, TextBlock Text, FontIcon Arrow, string Key)> _pcHeads = new();
    /// <summary>What was cut: shown faded until pasted, as Explorer shows it.</summary>
    private readonly HashSet<string> _pcCut = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Dimensions and lengths read so far, by path ("" while being read).</summary>
    private readonly Dictionary<string, (string Dimensions, string Length)> _pcProps = new(StringComparer.OrdinalIgnoreCase);

    private sealed class PcListRow
    {
        public required Grid Row;
        public required Border Highlight;
        public required Image Icon;
        public required TextBlock Name;
        /// <summary>One for each column after Name, in <see cref="PcColumnKeys"/>' order.</summary>
        public required TextBlock[] Cells;
        public required Grid GroupPart;
        public required TextBlock GroupText;
        public int Index = -1;
        public PcEntry? Entry;
        /// <summary>The group's line it shows, if it is one; and its icon's key (see LoadFileIcon), kept here rather than read back from WinUI.</summary>
        public string? Group, IconKey;
        /// <summary>What its highlight shows now: picked, the pointer's, the keys' outline (see PcHighlight).</summary>
        public bool ShowsPicked, ShowsHover, ShowsOutline;
    }

    /// <summary>The columns after Name, in order: Folder (while typing), then those the View menu can show.</summary>
    private static readonly string[] PcColumnKeys = { "folder", "modified", "created", "type", "size", "dimensions", "length" };

    private static readonly Dictionary<string, (string Word, double Width, bool Right, PcSort? Sort)> PcColumnLooks = new()
    {
        ["folder"] = ("FolderColumn", 170, false, null),
        ["modified"] = ("DateModified", 170, false, PcSort.Date),
        ["created"] = ("DateCreated", 170, false, PcSort.Created),
        ["type"] = ("TypeColumn", 210, false, PcSort.Type),
        ["size"] = ("Size", 100, true, PcSort.Size),
        ["dimensions"] = ("Dimensions", 110, false, null),
        ["length"] = ("Length", 90, false, null),
    };

    private double PcRowH => Math.Round((_board.Settings.PcCompact ? 26 : 32) * TextK);

    /// <summary>File Explorer's own glyph, for Open in Explorer in the menus and the address bar.</summary>
    private const string ExplorerGlyph = "";

    /// <summary>
    /// A column's text stands this far in from its edge, in the heads and in every row alike, so a head's
    /// highlight, which fills its column, has the text inside it as Explorer's do (Gu, 10 Dec 2026: the
    /// highlight began at the text, or far left of it for Name).
    /// </summary>
    private const double PcCellPad = 10;
    private double PcHeadH => Math.Round(32 * TextK);
    private const double PcCorner = 24;

    /// <summary>Whether a column shows now: Folder while typing, This PC's own four, else those chosen in View.</summary>
    private bool PcShows(string key)
    {
        if (_pc is not { } pc) return false;
        if (pc.Path.Length == 0) return key is "type" or "size" or "modified";
        if (key == "folder") return pc.Filter.Length > 0;
        return _board.Settings.PcColumns.Contains(key);
    }

    /// <summary>A column's head word: This PC's are its sizes, Total size and Free space.</summary>
    private string PcHeadWord(string key) => _pc?.Path.Length == 0 && key is "size" or "modified"
        ? Strings.Get(key == "size" ? "TotalSize" : "FreeSpace")
        : Strings.Get(PcColumnLooks[key].Word);

    /// <summary>The Details list: the column heads and the rows below them. Made once.</summary>
    private Grid PcList()
    {
        if (_pcList != null) return _pcList;
        Grid list = new() { Background = PadBrushes.Clear, Tag = "solid" };
        // It slides sideways into another folder.
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(list, true);
        list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        list.RowDefinitions.Add(new RowDefinition());
        AddHead("name", 0);
        for (int i = 0; i < PcColumnKeys.Length; i++) AddHead(PcColumnKeys[i], i + 1);
        // The heads' own menu: the columns to show, as Explorer's.
        _pcListHead.RightTapped += (_, e) =>
        {
            e.Handled = true;
            PcColumnsMenu(e.GetPosition(_stage));
        };
        list.Children.Add(_pcListHead);
        Border line = new() { Height = 1, Background = new SolidColorBrush(PadColors.Line(0.16)), Margin = new Thickness(-2, 2, -2, 4) };
        Grid.SetRow(line, 1);
        list.Children.Add(line);
        _pcRowsHost.Children.Add(_pcEmpty);
        _pcScrollList.Content = _pcRowsHost;
        _pcScrollList.ViewChanged += (_, _) => FillPcList(scrolled: true);
        Grid.SetRow(_pcScrollList, 2);
        list.Children.Add(_pcScrollList);
        // Empty space below the rows: no item is picked (with Ctrl, those picked stay, for a box that adds to them);
        // its menu is the folder's own.
        _pcRowsHost.PointerPressed += (_, e) =>
        {
            // Only the left button lets go of what is picked: a right-click acts on it (see PcRightClick).
            if (e.Handled || !e.GetCurrentPoint(_pcRowsHost).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            if (!CtrlDown()) PcPickNone();
            PcStartBand(e);
        };
        _pcRowsHost.RightTapped += (_, e) =>
        {
            if (e.Handled || _pc == null) return;
            e.Handled = true;
            PcRightClick(e.GetPosition(_stage));
        };
        HookPcDrag();
        _pcList = list;
        return list;

        void AddHead(string key, int column)
        {
            bool right = key != "name" && PcColumnLooks[key].Right;
            TextBlock text = new() { FontSize = 12.5, Foreground = PadBrushes.Muted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            FontIcon arrow = new() { FontSize = 8, Foreground = PadBrushes.Muted, Margin = new Thickness(6, 2, 0, 0), Visibility = Visibility.Collapsed };
            StackPanel inside = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            inside.Children.Add(text);
            inside.Children.Add(arrow);
            // The highlight holds the head's name (and its arrow), on the side its values line up on; the whole column
            // still takes the click (Gu, 12 Dec 2026: a highlight as wide as its column, or with room on one side, looked wrong).
            Border mark = new() { Child = inside, Background = PadBrushes.Clear, CornerRadius = new CornerRadius(6), Padding = new Thickness(PcCellPad - 1, 0, right ? 11 : PcCellPad - 1, 0), HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            Border cell = new() { Child = mark, Background = PadBrushes.Clear, Tag = "solid", Margin = new Thickness(1, 3, 1, 3) };
            Grid.SetColumn(cell, column);
            PcSort? sort = key == "name" ? PcSort.Name : PcColumnLooks[key].Sort;
            if (sort is { } by)
            {
                cell.PointerEntered += (_, _) => mark.Background = PadBrushes.Hover;
                cell.PointerExited += (_, _) => mark.Background = PadBrushes.Clear;
                cell.PointerPressed += (_, e) =>
                {
                    // Only the left button sorts: a right-click opens the columns menu (it sorted too, 11 Dec 2026).
                    if (!e.GetCurrentPoint(cell).Properties.IsLeftButtonPressed) return;
                    e.Handled = true;
                    if (!SecondOfDoubleClick(e)) PcSortBy(by);
                };
            }
            _pcListHead.Children.Add(cell);
            _pcHeads.Add((cell, text, arrow, key));
        }
    }

    /// <summary>The columns' widths, the same for the heads and every row; hidden ones are none wide.</summary>
    private void PcColumns(Grid grid)
    {
        double k = TextK;
        while (grid.ColumnDefinitions.Count < PcColumnKeys.Length + 1) grid.ColumnDefinitions.Add(new ColumnDefinition());
        SetWidth(0, new GridLength(1, GridUnitType.Star));
        for (int i = 0; i < PcColumnKeys.Length; i++)
            SetWidth(i + 1, new GridLength(PcShows(PcColumnKeys[i]) ? _pcWidths.GetValueOrDefault(PcColumnKeys[i], PcColumnLooks[PcColumnKeys[i]].Width * k) : 0));

        void SetWidth(int i, GridLength width)
        {
            if (grid.ColumnDefinitions[i].Width != width) grid.ColumnDefinitions[i].Width = width;
        }
    }

    /// <summary>Each column's width, from its head and its widest value (see PcFitColumns); a column not in it keeps its fixed width.</summary>
    private readonly Dictionary<string, double> _pcWidths = new();
    private readonly Dictionary<(string, double), double> _pcTextWidths = new();
    /// <summary>What <see cref="_pcWidths"/> were worked out from (see PcFitColumns).</summary>
    private (List<PcEntry>, List<PcEntry>, Dictionary<string, string>, string, bool, string, double)? _pcFitFor;

    /// <summary>
    /// Each column as wide as its contents need, its head (with room for the sort arrow) or its widest value, so a
    /// head's highlight, which fills its column, fits what is in it (Gu, 11 Dec 2026: Type's was wide and empty, Size's
    /// reached far left of its sizes). From all the folder's items, not only those a filter leaves, so typing doesn't
    /// move the columns. Dimensions and Length, read later, keep their fixed widths.
    /// </summary>
    private void PcFitColumns(PcView pc)
    {
        // Worked out again only when what they come from changes: every layout of the panel went through all the items.
        var from = (pc.Entries, pc.Deep, pc.Types, pc.Path, pc.Filter.Length > 0, string.Join(',', _board.Settings.PcColumns), TextK);
        if (_pcFitFor == from) return;
        _pcFitFor = from;
        _pcWidths.Clear();
        double k = TextK;
        List<PcEntry> all = pc.Entries.Concat(pc.Deep).ToList();
        List<PcEntry> files = all.Where(e => !e.IsFolder).ToList();
        foreach (string key in PcColumnKeys)
        {
            if (!PcShows(key) || key is "dimensions" or "length") continue;
            bool right = PcColumnLooks[key].Right;
            IEnumerable<string> values = key switch
            {
                "folder" => all.Select(e => RelativeFolder(pc, e)).OrderByDescending(v => v.Length).Take(5),
                "modified" when pc.Path.Length == 0 => all.Where(e => e.Size > 0).Select(e => PcFolder.Bytes(e.Free)),
                "modified" => all.Take(20).Select(e => PcFolder.When(e.Modified)).Append(PcFolder.When(new DateTime(2026, 12, 28, 23, 58, 0))),
                "created" => all.Take(20).Select(e => PcFolder.When(e.Created)).Append(PcFolder.When(new DateTime(2026, 12, 28, 23, 58, 0))),
                "type" => all.Select(TypeOf).Distinct(),
                "size" when pc.Path.Length == 0 => all.Where(e => e.Size > 0).Select(e => PcFolder.Bytes(e.Size)),
                "size" => files.Count > 0 ? new[] { PcFolder.SizeText(files.MaxBy(e => e.Size)!) } : Array.Empty<string>(),
                _ => Array.Empty<string>(),
            };
            // A head: its word, the arrow (8 and 6 apart) and its padding and margins (see AddHead); a value: its cell's margins (see NewPcListRow).
            double head = PcTextWidth(PcHeadWord(key), 12.5) + 16 * k + 2 * PcCellPad + 4;
            double value = values.Select(v => PcTextWidth(v, 13)).DefaultIfEmpty(0).Max() + (right ? PcCellPad + 12 : PcCellPad + 8);
            _pcWidths[key] = Math.Ceiling(Math.Min(Math.Max(head, value), 320 * k));
        }
    }

    /// <summary>How wide WinUI draws a text at a size (Windows' text size included), kept once measured.</summary>
    private double PcTextWidth(string text, double size)
    {
        if (text.Length == 0) return 0;
        if (_pcTextWidths.TryGetValue((text, size), out double width)) return width;
        TextBlock measure = new() { Text = text, FontSize = size };
        measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (_pcTextWidths.Count > 4000) _pcTextWidths.Clear();
        return _pcTextWidths[(text, size)] = measure.DesiredSize.Width;
    }

    /// <summary>A PC folder's tile was clicked: it is read, then opens in the panel; one that refuses or is gone says so.</summary>
    private async void OpenPcFolder(Item item)
    {
        string root = item.Path!;
        Steps.Note("pc folder");
        // From the search results: they go, so what is typed next filters the folder.
        if (_search.Text.Length > 0) _search.Text = "";
        (List<PcEntry>? entries, Dictionary<string, string>? types, Exception? error) = await ReadPc(root, null);
        if (!IsOpen || _closing) return;
        if (entries == null)
        {
            PcRefused(error, root, item);
            return;
        }
        if (_openFolder != null) CloseFolder(animate: false);
        PcView pc = new() { Id = item.Id, Root = root, Data = new FolderData { Name = item.Name }, Types = types! };
        PcTab tab = NewTab(root);
        tab.Entries = entries;
        pc.Tabs.Add(tab);
        _pc = pc;
        PcRows();
        _pcScrollList.ChangeView(null, 0, null, true);
        OpenFolder(item.Id);
        PcWatch();
    }

    private PcTab NewTab(string path)
    {
        PcTab tab = new() { Path = path };
        (tab.By, tab.Down) = PcSortOf(path);
        tab.GroupBy = PcGroupOf(path);
        return tab;
    }

    /// <summary>
    /// A folder's items (This PC's drives for "") and their type names, off the window thread; or what went wrong.
    /// Hidden items as the View menu has them.
    /// </summary>
    private async Task<(List<PcEntry>? Entries, Dictionary<string, string>? Types, Exception? Error)> ReadPc(string path, Dictionary<string, string>? known)
    {
        bool hidden = _board.Settings.PcHidden;
        try
        {
            List<PcEntry> entries = path.Length == 0
                ? await ShellThread.Run(() => PcFolder.Drives(Icons.DriveKind))
                : await Task.Run(() => PcFolder.Read(path, PcFolder.Most, hidden));
            Dictionary<string, string> types = await PcTypes(entries, known);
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
        List<string> wanted = entries.Where(e => !e.IsDrive).Select(TypeKey).Distinct(StringComparer.OrdinalIgnoreCase).Where(k => !types.ContainsKey(k)).ToList();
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

    private string TypeOf(PcEntry e) => e.Kind ?? _pc?.Types.GetValueOrDefault(TypeKey(e)) ?? "";

    /// <summary>Whether names lose a known extension: as Explorer has it, or as the View menu was set.</summary>
    private bool PcHideKnown => _board.Settings.PcExtensions switch { "show" => false, "hide" => true, _ => ExplorerHidesExtensions };

    private bool _explorerHides;
    private long _explorerHidesAt = long.MinValue / 2;

    /// <summary>Explorer's own setting, read from the registry at most every 2 s: it was read for every row drawn while scrolling.</summary>
    private bool ExplorerHidesExtensions
    {
        get
        {
            long now = Environment.TickCount64;
            if (now - _explorerHidesAt > 2000)
            {
                _explorerHides = PcFolder.HidesExtensions();
                _explorerHidesAt = now;
            }
            return _explorerHides;
        }
    }

    private string ShownName(PcEntry e) =>
        e.IsDrive || _pc is not { } pc ? e.Name : PcFolder.Shown(e, PcHideKnown, ext => pc.Types.GetValueOrDefault("?" + ext.ToLowerInvariant()) == "1");

    /// <summary>A folder that refuses: "No access", with Open in Explorer (which may ask Windows for rights); one that is gone: as a faded item.</summary>
    private void PcRefused(Exception? error, string path, Item? item)
    {
        // A folder gone or refused is shown, not an error: only something unexpected goes to the log.
        if (error is not (DirectoryNotFoundException or FileNotFoundException or UnauthorizedAccessException or null))
            ThisApp.Log($"pc folder: {error.GetType().Name} {error.Message}");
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
            PcSort by = kept.TrimEnd('-') switch { "date" => PcSort.Date, "created" => PcSort.Created, "type" => PcSort.Type, "size" => PcSort.Size, _ => PcSort.Name };
            return (by, down);
        }
        return PcFolder.Usual(path);
    }

    private PcGroup PcGroupOf(string path) =>
        _board.Layout.Groups.TryGetValue(SortKey(path), out string? kept)
            ? kept switch { "date" => PcGroup.Date, "type" => PcGroup.Type, "size" => PcGroup.Size, "name" => PcGroup.Name, _ => PcGroup.None }
            : PcFolder.UsualGroup(path);

    private static string SortKey(string path) => path.TrimEnd('\\').ToLowerInvariant();

    /// <summary>A column head clicked: sorted by it, or the other way if it already was. Dates start newest first, as in Explorer.</summary>
    private void PcSortBy(PcSort by)
    {
        if (_pc is not { } pc) return;
        PcSetSort(by, pc.Tab.By == by ? !pc.Tab.Down : by is PcSort.Date or PcSort.Created);
    }

    private void PcSetSort(PcSort by, bool down)
    {
        if (_pc is not { } pc) return;
        Steps.Note("pc folder sorted");
        pc.Tab.By = by;
        pc.Tab.Down = down;
        string word = by switch { PcSort.Date => "date", PcSort.Created => "created", PcSort.Type => "type", PcSort.Size => "size", _ => "name" };
        if (pc.Path.Length > 0)
        {
            _board.Layout.Sorts[SortKey(pc.Path)] = word + (down ? "-" : "");
            _board.Save();
        }
        PcRows();
        LayoutFolder();
    }

    private void PcSetGroup(PcGroup group)
    {
        if (_pc is not { } pc) return;
        pc.Tab.GroupBy = group;
        if (pc.Path.Length > 0)
        {
            _board.Layout.Groups[SortKey(pc.Path)] = group.ToString().ToLowerInvariant();
            _board.Save();
        }
        PcRows();
        LayoutFolder();
    }

    /// <summary>The rows from the items, the order, the groups and what is typed.</summary>
    private void PcRows()
    {
        if (_pc is not { } pc) return;
        PcTab tab = pc.Tab;
        // The item the keys' row is on, so a new order or a change on the disk doesn't move the outline to another one.
        string? keys = pc.RowsTab == tab && tab.Current >= 0 && tab.Current < pc.Rows.Count ? pc.Rows[tab.Current].Entry?.FullPath : null;
        if (pc.Filter.Length == 0)
        {
            pc.Rows = PcFolder.Rows(pc.Entries, tab.By, tab.Down, TypeOf, pc.Path.Length == 0 ? PcGroup.None : tab.GroupBy, DateTime.Now);
            tab.Rows = pc.Rows.Count;
        }
        else
        {
            // Typing: this folder's matches in its order, then those in its subfolders, as Explorer's search results.
            List<PcEntry> own = pc.Entries.Where(e => e.Name.Contains(pc.Filter, StringComparison.OrdinalIgnoreCase)).ToList();
            pc.Rows = PcFolder.Rows(own, tab.By, tab.Down, TypeOf, PcGroup.None, DateTime.Now);
            HashSet<string> listed = new(own.Select(e => e.FullPath), StringComparer.OrdinalIgnoreCase);
            pc.Rows.AddRange(pc.Deep.Where(e => !listed.Contains(e.FullPath)).Select(e => new PcRowData(null, e)));
        }
        // What is picked stays picked where it still is; the keys' row follows its item.
        HashSet<string> there = new(pc.Rows.Where(r => r.Entry != null).Select(r => r.Entry!.FullPath), StringComparer.OrdinalIgnoreCase);
        tab.Picked.RemoveWhere(p => !there.Contains(p));
        int kept = keys == null ? -1 : pc.Rows.FindIndex(r => r.Entry != null && SamePath(r.Entry.FullPath, keys));
        tab.Current = tab.Picked.Count > 0 ? pc.Rows.FindIndex(r => r.Entry != null && tab.Picked.Contains(r.Entry.FullPath))
            : kept >= 0 ? kept : Math.Min(tab.Current, pc.Rows.Count - 1);
        pc.RowsTab = tab;
    }

    /// <summary>Puts the rows in view, and some above and below, into the rows made for them: a folder can list a thousand items.</summary>
    /// <param name="scrolled">
    /// Only scrolled: a row that still shows its item isn't filled again. Every row was, at each of the many steps of a scroll
    /// (0.64 ms and 30 KB a step for 66 rows, 14 Dec 2026); whatever else changes the rows fills them all.
    /// </param>
    private void FillPcList(bool scrolled = false)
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
        List<string> props = new();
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
            PcRowData data = pc.Rows[index];
            if (!scrolled || slot.Index != index || !ReferenceEquals(slot.Entry, data.Entry) || slot.Group != data.Group) FillPcListRow(slot, index, data);
            // As when every row was filled: the pointer's highlight goes as the list moves under it.
            else if (slot.ShowsHover) PcHighlight(slot);
            if (slot.IconKey is { } key) wanted.Add(key);
            if (slot.Entry is { IsFolder: false } e && (PcShows("dimensions") || PcShows("length")) && !_pcProps.ContainsKey(e.FullPath)) props.Add(e.FullPath);
        }
        lock (_iconsAsked) _listIconsWanted = wanted;
        if (props.Count > 0) PcReadProps(props);
        PcRenameFollow();
    }

    private void FillPcListRow(PcListRow slot, int index, PcRowData data)
    {
        if (slot.Row.Height != PcRowH) slot.Row.Height = PcRowH;
        slot.Index = index;
        slot.Row.Margin = new Thickness(0, index * PcRowH, 0, 0);
        slot.Row.Visibility = Visibility.Visible;
        slot.Entry = data.Entry;
        slot.Group = data.Group;
        bool group = data.Group != null;
        slot.GroupPart.Visibility = group ? Visibility.Visible : Visibility.Collapsed;
        slot.Icon.Visibility = slot.Name.Visibility = group ? Visibility.Collapsed : Visibility.Visible;
        foreach (TextBlock cell in slot.Cells) cell.Visibility = group ? Visibility.Collapsed : Visibility.Visible;
        PcHighlight(slot);
        if (group)
        {
            string g = data.Group!;
            slot.GroupText.Text = g.StartsWith('=') ? g[1..] : Strings.Get(g);
            slot.Icon.Tag = slot.IconKey = null;
            return;
        }
        PcEntry e = data.Entry!;
        slot.Name.Text = ShownName(e);
        bool cut = _pcCut.Contains(e.FullPath);
        slot.Name.Opacity = slot.Icon.Opacity = cut || e.Hidden ? 0.55 : 1;
        PcView pc = _pc!;
        for (int i = 0; i < PcColumnKeys.Length; i++)
        {
            string key = PcColumnKeys[i];
            slot.Cells[i].Text = !PcShows(key) ? "" : key switch
            {
                "folder" => RelativeFolder(pc, e),
                "modified" => e.IsDrive ? (e.Size > 0 ? PcFolder.Bytes(e.Free) : "") : PcFolder.When(e.Modified),
                "created" => e.IsDrive ? "" : PcFolder.When(e.Created),
                "type" => TypeOf(e),
                "size" => e.IsDrive ? (e.Size > 0 ? PcFolder.Bytes(e.Size) : "") : PcFolder.SizeText(e),
                "dimensions" => _pcProps.GetValueOrDefault(e.FullPath).Dimensions ?? "",
                "length" => _pcProps.GetValueOrDefault(e.FullPath).Length ?? "",
                _ => "",
            };
        }
        // A drive's or a known folder's own icon (Downloads' arrow), as Explorer shows them; others by kind.
        slot.IconKey = LoadFileIcon(e.FullPath, e.Name, e.IsFolder, slot.Icon, own: e.IsDrive || PcOwnIcon(e.FullPath));
    }

    /// <summary>
    /// Picked rows show Windows' selection colour; the others none (the pointer's own highlight comes and goes). Set only
    /// where it changes: a click set every row's three parts, with new brushes.
    /// </summary>
    private void PcHighlight(PcListRow slot)
    {
        bool picked = slot.Entry != null && _pc?.Tab.Picked.Contains(slot.Entry.FullPath) == true;
        bool current = slot.Entry != null && slot.Index == _pc?.Tab.Current && _pc.Tab.Picked.Count == 0;
        if (picked != slot.ShowsPicked || slot.ShowsHover)
        {
            slot.Highlight.Background = picked ? PadBrushes.Selected : null;
            slot.ShowsPicked = picked;
            slot.ShowsHover = false;
        }
        if (current != slot.ShowsOutline)
        {
            slot.Highlight.BorderThickness = new Thickness(current ? 1 : 0);
            slot.Highlight.BorderBrush = current ? PadBrushes.Outline : null;
            slot.ShowsOutline = current;
        }
    }

    private void PcHighlightAll()
    {
        foreach (PcListRow slot in _pcPool) if (slot.Index >= 0) PcHighlight(slot);
    }

    /// <summary>Where a match is, from the folder shown: its own name for its own items, "Projects\Notes" for one further in.</summary>
    private static string RelativeFolder(PcView pc, PcEntry e)
    {
        if (SamePath(e.Folder, pc.Path)) return PcFolderName(pc, pc.Path);
        string relative = System.IO.Path.GetRelativePath(pc.Path, e.Folder);
        return relative.StartsWith("..") ? e.Folder : relative;
    }

    /// <summary>A folder's name as the panel shows it: the added folder by its tile's name, This PC, a drive by its letter.</summary>
    private static string PcFolderName(PcView pc, string path)
    {
        if (path.Length == 0) return Strings.Get("ThisPC");
        if (SamePath(path, pc.Root)) return pc.Data.Name;
        string name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
        return name.Length > 0 ? name : path.TrimEnd('\\');
    }

    private static bool SamePath(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private void NewPcListRow()
    {
        Grid row = new() { Height = PcRowH, VerticalAlignment = VerticalAlignment.Top, Tag = "solid", Background = PadBrushes.Clear };
        PcColumns(row);
        Border highlight = new() { CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 1, 0, 1) };
        Grid.SetColumnSpan(highlight, PcColumnKeys.Length + 1);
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
        TextBlock[] cells = new TextBlock[PcColumnKeys.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i] = Cell(13, PadColors.Muted);
            if (PcColumnLooks[PcColumnKeys[i]].Right)
            {
                cells[i].HorizontalAlignment = HorizontalAlignment.Right;
                cells[i].Margin = new Thickness(0, 0, 12, 0);
            }
            Grid.SetColumn(cells[i], i + 1);
            row.Children.Add(cells[i]);
        }
        // A group's line, as Explorer's: its name and a line across.
        Grid group = new() { ColumnSpacing = 12, Padding = new Thickness(PcCellPad, 0, 4, 0), Visibility = Visibility.Collapsed };
        group.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        group.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock groupText = Cell(13, PadColors.Text);
        groupText.Margin = new Thickness(0);
        group.Children.Add(groupText);
        Border groupLine = new() { Height = 1, Background = new SolidColorBrush(PadColors.Line(0.16)), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(groupLine, 1);
        group.Children.Add(groupLine);
        Grid.SetColumnSpan(group, PcColumnKeys.Length + 1);
        row.Children.Add(group);
        PcListRow slot = new() { Row = row, Highlight = highlight, Icon = image, Name = title, Cells = cells, GroupPart = group, GroupText = groupText };
        row.PointerEntered += (_, _) =>
        {
            if (slot.Entry == null || (_pc?.Tab.Picked.Contains(slot.Entry.FullPath) ?? false)) return;
            highlight.Background = PadBrushes.Hover;
            slot.ShowsHover = true;
        };
        row.PointerExited += (_, _) => PcHighlight(slot);
        row.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (slot.Entry != null) PcRowPressed(slot, e);
        };
        row.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (slot.Entry != null) PcRowTapped(slot, e);
        };
        row.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            PcRowDoubleTapped(slot);
        };
        row.RightTapped += (_, e) =>
        {
            e.Handled = true;
            PcRightClick(e.GetPosition(_stage));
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

    /// <summary>Known folders (Desktop, Downloads…) and drives show their own icons; other folders Windows' folder.</summary>
    private static bool PcOwnIcon(string path) => path.Length <= 3 || PcKnownPaths.Value.Contains(path.TrimEnd('\\'));

    /// <summary>Explorer's own folders, as its navigation pane lists them first.</summary>
    private static readonly Lazy<List<(string Path, string Name)>> PcKnownFolders = new(() =>
    {
        List<(string, string)> list = new();
        void Add(string path)
        {
            if (path.Length > 0 && Directory.Exists(path)) list.Add((path, System.IO.Path.GetFileName(path)));
        }
        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(Ranker.DownloadsFolder);
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        return list;
    });

    /// <summary>The known folders' paths, for a lookup at each row: each row searched the list, trimming both paths.</summary>
    private static readonly Lazy<HashSet<string>> PcKnownPaths = new(() => new(PcKnownFolders.Value.Select(k => k.Path.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase));

    // Going places: into a folder, back, forward, up, to another tab.

    /// <summary>
    /// How a folder is gone to: Push into it (Back can return), Back and Forward through the tab's history, Up to a
    /// folder above it (Up or the path's names; history unchanged), Stay to read the shown one again.
    /// </summary>
    private enum PcHow { Push, Back, Forward, Up, Stay }

    /// <summary>
    /// Another folder in the current tab ("" for This PC): deeper slides in from the right, back and up from the left.
    /// What was typed is cleared; Back and Forward remember where it has been, as Explorer's.
    /// </summary>
    private async void PcGo(string path, PcHow how = PcHow.Push)
    {
        if (_pc is not { } pc) return;
        Steps.Note("pc folder go");
        EndPcRename(save: true);
        PcTab tab = pc.Tab;
        // The folder left isn't watched any more: a change there would be read into this one.
        pc.Watcher?.Dispose();
        pc.Watcher = null;
        pc.Again?.Stop();
        int version = ++pc.Version;
        (List<PcEntry>? entries, Dictionary<string, string>? types, Exception? error) = await ReadPc(path, pc.Types);
        if (_pc != pc || pc.Version != version || pc.Tab != tab) return;
        if (entries == null)
        {
            PcRefused(error, path, null);
            PcWatch();
            return;
        }
        bool deeper = how == PcHow.Forward || how == PcHow.Push && path.Length > 0 && (tab.Path.Length == 0 || path.StartsWith(tab.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        // The history changes only once the folder has been read: changed before, a folder that couldn't be read
        // (gone since) lost a step, and two quick Backs listed one place twice and dropped another.
        if (how == PcHow.Push && !SamePath(tab.Path, path))
        {
            tab.Back.Add(tab.Path);
            tab.Forward.Clear();
        }
        else if (how == PcHow.Back && tab.Back.Count > 0 && SamePath(tab.Back[^1], path))
        {
            tab.Back.RemoveAt(tab.Back.Count - 1);
            tab.Forward.Add(tab.Path);
        }
        else if (how == PcHow.Forward && tab.Forward.Count > 0 && SamePath(tab.Forward[^1], path))
        {
            tab.Forward.RemoveAt(tab.Forward.Count - 1);
            tab.Back.Add(tab.Path);
        }
        string came = tab.Path;
        tab.Path = path;
        tab.Entries = entries;
        // A tab come back to (Stay) keeps what was picked in it and its order, as Explorer's tabs do.
        if (how != PcHow.Stay)
        {
            tab.Picked.Clear();
            tab.Current = -1;
            tab.Anchor = null;
            (tab.By, tab.Down) = PcSortOf(path);
            tab.GroupBy = PcGroupOf(path);
        }
        pc.Types = types!;
        pc.Deep = new();
        if (_search.Text.Length > 0) _search.Text = "";
        pc.Filter = "";
        PcRows();
        // Going up or back, the folder come from has the keys' outline, as Explorer shows where it was; it isn't picked,
        // so a right-click still gives this folder's menu, as with nothing clicked (Gu, 11 Dec 2026).
        if (how != PcHow.Stay && !deeper && pc.Rows.FindIndex(r => r.Entry != null && SamePath(r.Entry.FullPath, came)) is var at && at >= 0)
            tab.Current = at;
        _pcScrollList.ChangeView(null, tab.Current > 0 ? Math.Max(0, tab.Current * PcRowH - _pcScrollList.ViewportHeight / 2) : 0, null, true);
        LayoutFolder();
        if (_pcList != null && how != PcHow.Stay)
        {
            Motion2.SlideFrom(_pcList, new Vector2(deeper ? 40 : -40, 0));
            Motion2.Fade(_pcList, 0, 0);
            Motion2.Fade(_pcList, 1, 180);
        }
        PcWatch();
        PcPreviewSoon();
    }

    /// <summary>Back one place in the tab's history; PcGo moves it there once the folder is read.</summary>
    private void PcBack()
    {
        if (_pc is not { } pc || pc.Tab.Back.Count == 0) return;
        PcGo(pc.Tab.Back[^1], PcHow.Back);
    }

    private void PcForward()
    {
        if (_pc is not { } pc || pc.Tab.Forward.Count == 0) return;
        PcGo(pc.Tab.Forward[^1], PcHow.Forward);
    }

    /// <summary>Up one folder; from a drive's top to This PC.</summary>
    private void PcUp()
    {
        if (_pc is not { } pc || pc.Path.Length == 0) return;
        string? up = System.IO.Path.GetDirectoryName(pc.Path.TrimEnd('\\'));
        PcGo(string.IsNullOrEmpty(up) ? "" : up.Length == 2 ? up + "\\" : up, PcHow.Up);
    }

    /// <summary>The folder read again, what is picked kept (F5, and after a change Launchpad made itself).</summary>
    private async void PcRefresh(IEnumerable<string>? pick = null)
    {
        if (_pc is not { } pc) return;
        PcTab tab = pc.Tab;
        int version = ++pc.Version;
        string path = tab.Path;
        (List<PcEntry>? entries, Dictionary<string, string>? types, _) = await ReadPc(path, pc.Types);
        if (_pc != pc || pc.Version != version || pc.Tab != tab || entries == null || !SamePath(tab.Path, path)) return;
        tab.Entries = entries;
        pc.Types = types!;
        if (pick != null)
        {
            tab.Picked.Clear();
            foreach (string p in pick) tab.Picked.Add(p);
        }
        PcRows();
        if (pick != null && tab.Current >= 0) PcScrollTo(tab.Current);
        LayoutFolder();
        PcPreviewSoon();
    }

    private void PcScrollTo(int index)
    {
        double rowH = PcRowH, top = index * rowH;
        if (top - rowH < _pcScrollList.VerticalOffset) _pcScrollList.ChangeView(null, Math.Max(0, top - rowH), null, true);
        else if (top + rowH > _pcScrollList.VerticalOffset + _pcScrollList.ViewportHeight) _pcScrollList.ChangeView(null, top + rowH - _pcScrollList.ViewportHeight, null, true);
    }

    // Tabs: each its own folder, history and picks, as Explorer's.

    private void PcNewTab(string path, bool show = true)
    {
        if (_pc is not { } pc || pc.Tabs.Count >= 12) return;
        Steps.Note("pc new tab");
        pc.Tabs.Insert(pc.TabIndex + 1, NewTab(path));
        if (show) PcSwitchTab(pc.TabIndex + 1, read: true);
        else
        {
            PcReadTab(pc.Tabs[pc.TabIndex + 1]);
            LayoutFolder();
        }
    }

    /// <summary>Reads a tab that isn't shown, so its name and contents are ready when it is.</summary>
    private async void PcReadTab(PcTab tab)
    {
        if (_pc is not { } pc) return;
        (List<PcEntry>? entries, Dictionary<string, string>? types, _) = await ReadPc(tab.Path, pc.Types);
        if (_pc != pc || entries == null) return;
        tab.Entries = entries;
        tab.Rows = entries.Count;
        foreach ((string k, string v) in types!) pc.Types[k] = v;
        // The panel may grow for it now, rather than when it is shown.
        LayoutFolder();
    }

    private void PcSwitchTab(int index, bool read = false)
    {
        if (_pc is not { } pc || index < 0 || index >= pc.Tabs.Count) return;
        EndPcRename(save: true);
        pc.TabIndex = index;
        if (_search.Text.Length > 0) _search.Text = "";
        pc.Filter = "";
        pc.Deep = new();
        PcRows();
        _pcScrollList.ChangeView(null, 0, null, true);
        LayoutFolder();
        // Read again: it may have changed while another tab was in front.
        PcGo(pc.Tab.Path, PcHow.Stay);
    }

    private void PcCloseTab(int index)
    {
        if (_pc is not { } pc || index < 0 || index >= pc.Tabs.Count) return;
        if (pc.Tabs.Count == 1)
        {
            CloseFolder();
            return;
        }
        // A name being typed is kept first, while the tab it is in is still there: ending it later redrew the rows of a
        // tab number past the end (the front tab was the last one, closed by its ×), and the panel stopped working.
        EndPcRename(save: true);
        int front = Math.Min(index <= pc.TabIndex ? Math.Max(0, pc.TabIndex - (index < pc.TabIndex ? 1 : 0)) : pc.TabIndex, pc.Tabs.Count - 2);
        pc.Tabs.RemoveAt(index);
        pc.TabIndex = front;
        PcSwitchTab(front);
    }

    // Typing filters the folder, then its subfolders through Everything.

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
            pc.Tab.Picked.Clear();
            PcRows();
            pc.Tab.Current = filter.Length > 0 ? pc.Rows.FindIndex(r => r.Entry != null) : -1;
            _pcScrollList.ChangeView(null, 0, null, true);
            LayoutFolder();
        }
        if (filter.Length == 0 || pc.Path.Length == 0 || !Everything.IsRunning) return;
        string words = string.Join(' ', filter.Replace("\"", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => $"\"{w}\""));
        string root = pc.Path.TrimEnd('\\');
        List<Hit>? hits = await Everything.QueryAsync($"\"{root}\\\" {words}", Everything.SortName, 300, () => _pc != pc || pc.FilterVersion != version);
        if (hits == null || _pc != pc || pc.FilterVersion != version) return;
        bool hidden = _board.Settings.PcHidden;
        List<PcEntry> deep = await Task.Run(() => hits.Select(h => DeepEntry(h, root, hidden)).OfType<PcEntry>().Take(200).ToList());
        if (_pc != pc || pc.FilterVersion != version) return;
        pc.Types = await PcTypes(deep, pc.Types);
        if (_pc != pc || pc.FilterVersion != version) return;
        pc.Deep = deep;
        PcRows();
        if (pc.Tab.Current < 0) pc.Tab.Current = pc.Rows.FindIndex(r => r.Entry != null);
        LayoutFolder();
    }

    /// <summary>
    /// A match from Everything as a row: inside a subfolder (this folder's own are listed already), shown as the list
    /// shows items (see <see cref="PcFolder.Shows"/>), not under a folder whose name starts with a dot (.git), nor a file no one opens.
    /// </summary>
    private static PcEntry? DeepEntry(Hit h, string root, bool hidden)
    {
        try
        {
            if (string.Equals(h.Folder.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase)) return null;
            string full = h.FullPath;
            string relative = System.IO.Path.GetRelativePath(root, full);
            if (relative.StartsWith("..") || relative.Split('\\').Any(s => s.StartsWith('.'))) return null;
            if (Places.Never(full, h.IsFolder)) return null;
            FileSystemInfo info = h.IsFolder ? new DirectoryInfo(full) : new FileInfo(full);
            if (!info.Exists || !PcFolder.Shows(info.Attributes, hidden)) return null;
            return new PcEntry(h.Name, full, h.IsFolder, info.LastWriteTime, info is FileInfo f ? f.Length : 0, info.CreationTime, Hidden: (info.Attributes & FileAttributes.Hidden) != 0);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Dimensions (pictures, videos) and lengths (music, videos) of the rows in view, read by Windows on the icons' thread.</summary>
    private void PcReadProps(List<string> paths)
    {
        foreach (string p in paths) _pcProps[p] = ("", "");
        ShellThread.PostIcon(() =>
        {
            List<(string, string, string)> read = paths.Select(p => (p, Icons.Dimensions(p) ?? "", Icons.Length(p) ?? "")).ToList();
            DispatcherQueue.TryEnqueue(() =>
            {
                foreach ((string p, string d, string l) in read) _pcProps[p] = (d, l);
                if (_pcProps.Count > 5000) _pcProps.Clear();
                FillPcList();
            });
        });
    }

    /// <summary>
    /// The folder shown is watched while it is open, so a download that finishes or a file that goes shows
    /// within a second (read again 0.4 s after a change, at most that often); nothing watches it once it is closed.
    /// </summary>
    private void PcWatch()
    {
        if (_pc is not { } pc) return;
        pc.Watcher?.Dispose();
        pc.Watcher = null;
        if (pc.Path.Length == 0) return;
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
            pc.Again.Tick += (_, _) =>
            {
                // Not while a name is being typed: the rows would move under it.
                if (_pc == pc && _pcRenameBox == null) PcRefresh();
            };
        }
        // At most every 0.4 s while a download keeps writing, not only once it stops.
        if (!pc.Again.IsRunning) pc.Again.Start();
    }

    /// <summary>The panel closes: the watching stops, and what was typed to filter goes.</summary>
    private void PcClosed()
    {
        if (_pc is not { } pc) return;
        EndPcRename(save: true);
        pc.Watcher?.Dispose();
        pc.Again?.Stop();
        _pc = null;
        _pcPreviewTimer?.Stop();
        // A folder's size being counted for the preview stops too: it read the disk for up to 20 s after closing.
        _pcSizing?.Cancel();
        lock (_iconsAsked) _listIconsWanted = new(StringComparer.OrdinalIgnoreCase);
        if (_search.Text.Length > 0) _search.Text = "";
    }

    /// <summary>The mouse's back and forward buttons over the panel, as in Explorer.</summary>
    private void OnPcBackButton(object sender, PointerRoutedEventArgs e)
    {
        if (_pc == null) return;
        var props = e.GetCurrentPoint(_root).Properties;
        if (props.IsXButton1Pressed)
        {
            e.Handled = true;
            PcBack();
        }
        else if (props.IsXButton2Pressed)
        {
            e.Handled = true;
            PcForward();
        }
    }
}
