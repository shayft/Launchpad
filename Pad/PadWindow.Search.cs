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
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.System;
using Windows.UI;

namespace Launchpad.Pad;

/// <summary>
/// Search: a Launchpad section from the first letter, then a This PC section from Everything from
/// two letters (or one Chinese character), in Launchpad's own order. Nothing appears twice. This PC
/// shows 15 rows, and all it found after Show more.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>Windows' text size as the layout has it (1 at 100%): rows and the search field grow with it.</summary>
    private double TextK => Math.Max(1, _m.TextScale);
    private double PcRowHeight => Math.Round(36 * TextK);
    private double PcLastHeight => Math.Round(34 * TextK);
    /// <summary>The row height the This PC rows were last given.</summary>
    private double _pcRowsAt;
    private static Color Muted => PadColors.Muted;

    private readonly Grid _resultsHost = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly StackPanel _resultsStack = new() { Spacing = 8 };
    private readonly TextBlock _localHead = Head();
    private readonly StackPanel _localRows = new() { Spacing = 4 };
    private readonly TextBlock _pcHead = Head();
    private readonly Border _pcBox = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(4) };
    /// <summary>As tall as all its rows together, though only those in view and some around them are made (see <see cref="FillPcRows"/>).</summary>
    private readonly Grid _pcRows = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly ScrollViewer _pcScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled, RequestedTheme = ElementTheme.Dark };
    private readonly StackPanel _pcStatus = new() { Orientation = Orientation.Horizontal, Spacing = 12, Visibility = Visibility.Collapsed };
    private readonly TextBlock _pcStatusText = new() { Foreground = new SolidColorBrush(PadColors.Text), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _pcStart = new();
    private readonly TextBlock _noResults = new() { Foreground = new SolidColorBrush(Muted), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 0), Visibility = Visibility.Collapsed };
    private readonly List<TileEntry> _tileEntries = new();
    private readonly Dictionary<string, ImageSource> _smallIcons = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Icons asked for and not here yet, and those a row in view still wants.</summary>
    private readonly HashSet<string> _iconsAsked = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _iconsWanted = new(StringComparer.OrdinalIgnoreCase);
    private bool _showScores;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _pcTimer;
    private bool _resultsShown;
    private int _entryIndex = -1;
    private int _pcVersion;
    /// <summary>The search (a <see cref="_pcVersion"/>) whose This PC rows are showing: Enter doesn't open one of them while a newer search is on its way.</summary>
    private int _pcShownFor;
    /// <summary>When the text changed that This PC searches for (milliseconds since Windows started), and how long Everything had loaded by then.</summary>
    private long _pcAskedAt, _pcLoadingBefore;
    private bool _showMore;
    private int _tilesPerRow = 6;
    private List<Ranked> _pcResults = new();
    /// <summary>The This PC rows listed: the first of <see cref="_pcResults"/>, or all of them after Show more.</summary>
    private int _pcShown;
    private bool _pcRunning;

    private sealed record TileEntry(Tile Tile, Action<bool> Activate);

    /// <summary>What the arrow keys move through, in order: the tiles, the This PC rows, Show more, Open in Everything.</summary>
    private enum EntryKind { None, Tile, Row, More, Everything }

    /// <summary>
    /// Result tiles and This PC rows are made once and filled in again for each keystroke. Making new
    /// ones each time was what grew memory while searching: WinUI keeps what it drew for every
    /// element it was given (measured 16 Nov 2026).
    /// </summary>
    private readonly Dictionary<string, Tile> _resultTiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel[] _localRowPanels = { new() { Orientation = Orientation.Horizontal }, new() { Orientation = Orientation.Horizontal } };
    private int _localCount;
    private readonly List<PcRow> _pcRowPool = new();
    /// <summary>How many rows are made at most: twice as many as fit, so there are some above and below while scrolling.</summary>
    private int _pcPoolSize = 48;
    private Grid? _pcLast;
    private Border? _pcMore, _pcEverything;
    private static readonly SolidColorBrush SelectedBrush = new(PadColors.Selected), ClearBrush = new(Colors.Transparent);

    /// <summary>One This PC row, filled in again for each result it shows.</summary>
    private sealed class PcRow
    {
        public required Grid Row;
        public required Border Highlight;
        public required Image Icon;
        public required TextBlock Name, Folder, Breakdown, Kind;
        public Ranked? Result;
        /// <summary>Its place among the results.</summary>
        public int Index = -1;
    }

    private static TextBlock Head() => new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(PadColors.Text), Opacity = 0.85, Margin = new Thickness(4, 0, 0, 0) };

    /// <summary>Makes a text box plain white text on the dimmed screen: no border, no accent line, a see-through background.</summary>
    private static void StyleText(TextBox box, Color background)
    {
        SolidColorBrush clear = new(background), white = new(PadColors.Text), muted = new(Muted), none = new(Colors.Transparent);
        foreach (string state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            box.Resources["TextControlBackground" + state] = clear;
            box.Resources["TextControlBorderBrush" + state] = none;
            box.Resources["TextControlForeground" + state] = white;
            box.Resources["TextControlPlaceholderForeground" + state] = muted;
            box.Resources["TextControlButtonForeground" + state] = white;
        }
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        box.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        box.Resources["TextControlSelectionHighlightColor"] = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255));
        box.Resources["TextControlButtonBackgroundPointerOver"] = new SolidColorBrush(Plates.White(0.12));
        box.Resources["TextControlButtonBackgroundPressed"] = new SolidColorBrush(Plates.White(0.2));
        // Setting a key a second time throws in WinUI, so Pressed is the only state not set above.
        box.Resources["TextControlButtonForegroundPressed"] = white;
        box.Foreground = white;
        box.Background = clear;
        box.BorderThickness = new Thickness(0);
        box.CornerRadius = new CornerRadius(4);
    }

    private const double SearchGlyphLeft = 10;
    private double SearchWidth => Math.Round(286 * TextK);
    private double SearchHeight => Math.Round(30 * TextK);
    private double SearchWordLeft => Math.Round(31 * TextK);
    private readonly FontIcon _searchGlyph = new() { Glyph = Glyphs.Search, FontSize = 13, Foreground = new SolidColorBrush(PadColors.Text), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(SearchGlyphLeft, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    /// <summary>"Search", in the middle of the field until something is typed: a text block of Launchpad's own, as the text box's placeholder can't slide (see <see cref="HideEmptyCaret"/>).</summary>
    private readonly TextBlock _searchWord = new() { FontSize = 15, FontWeight = FontWeights.SemiLight, Foreground = new SolidColorBrush(PadColors.High ? PadColors.Text : Color.FromArgb(255, 0xF2, 0xF2, 0xF2)), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(31, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    /// <summary>How far to the right the glyph and the word are: to the middle while the field is empty.</summary>
    private float _searchShift;

    /// <summary>
    /// Top centre, as macOS draws it (measured, 1 Dec 2026, at this screen's size): 286 × 30, white at 4%
    /// (macOS's 7% makes the word harder to read on a bright wallpaper) with an outline of white at 20%, the glyph and "Search" in the middle until something is typed.
    /// It stands in a row 36 high. It has the keyboard whenever the Launchpad is open, so typing anywhere searches.
    /// </summary>
    private void BuildSearchBox()
    {
        _searchBox.CornerRadius = new CornerRadius(7);
        _searchBox.Background = new SolidColorBrush(PadColors.Field(0.04));
        _searchBox.BorderBrush = new SolidColorBrush(PadColors.Line(0.2));
        _searchBox.BorderThickness = new Thickness(1);
        _searchBox.HorizontalAlignment = HorizontalAlignment.Center;
        _searchBox.VerticalAlignment = VerticalAlignment.Top;
        _searchBox.Tag = "solid";
        Grid inside = new();
        inside.Children.Add(_searchGlyph);
        inside.Children.Add(_searchWord);
        StyleText(_search, Colors.Transparent);
        _search.FontSize = 14;
        _search.MinHeight = 0;
        _search.VerticalAlignment = VerticalAlignment.Center;
        _search.IsSpellCheckEnabled = false;
        _search.TextChanged += (_, _) =>
        {
            HideEmptyCaret();
            PlaceSearchWord(animate: true);
            OnSearchChanged();
        };
        _search.Loaded += (_, _) => HideEmptyCaret();
        // Its width is known once it is laid out, and changes with the language.
        _searchWord.SizeChanged += (_, _) => PlaceSearchWord(animate: false);
        _search.LostFocus += OnSearchLostFocus;
        // Under the glyph and the word: in high contrast Windows gives the text box a solid background,
        // which hid them while the field was empty (2 Dec 2026). Neither takes clicks, so the box still does.
        inside.Children.Insert(0, _search);
        _searchBox.Child = inside;
        _searchBox.PointerPressed += (_, e) => e.Handled = true;
    }

    /// <summary>The glyph and the word in the middle while the field is empty; typing slides the glyph to the left end and takes the word away.</summary>
    private void PlaceSearchWord(bool animate)
    {
        bool empty = _search.Text.Length == 0;
        double middle = (SearchWidth - 2 - (SearchWordLeft - SearchGlyphLeft) - _searchWord.ActualWidth) / 2 - SearchGlyphLeft;
        float to = empty ? (float)Math.Max(0, middle) : 0;
        if (to == _searchShift && (_searchWord.Opacity == 1) == empty) return;
        int ms = animate && IsOpen ? 150 : 0;
        Motion2.Shift(_searchGlyph, to, ms);
        Motion2.Shift(_searchWord, to, ms);
        _searchShift = to;
        // At once when typing starts: the first letter comes where the word was going.
        _searchWord.Opacity = empty ? 1 : 0;
    }

    /// <summary>The field's size at Windows' text size: 286 x 30 at 100%, larger with larger text, so typed text isn't cut off.</summary>
    private void SizeSearchBox()
    {
        if (_searchBox.Height == SearchHeight && _searchBox.Width == SearchWidth) return;
        _searchBox.Width = SearchWidth;
        _searchBox.Height = SearchHeight;
        _search.Height = SearchHeight - 2;
        // A line in the middle of the box: the text box puts it at the top, whatever its alignment says.
        _search.Padding = new Thickness(10, Math.Round(4 * TextK), 4, 0);
        _search.Margin = new Thickness(SearchWordLeft - 10, 0, 0, 0);
        _searchWord.Margin = new Thickness(SearchWordLeft, 0, 0, 1);
        PlaceSearchWord(animate: false);
    }

    private FrameworkElement? _searchContent;

    /// <summary>
    /// While the field is empty, the part of it that draws text is hidden, and with it the text
    /// cursor. Each time the cursor started blinking again (on opening, and on the first scroll after
    /// five seconds still), WinUI drew the window again, and the slide it started lost three frames.
    /// "Search" is a text block of Launchpad's own, so it stays.
    /// </summary>
    private void HideEmptyCaret()
    {
        _searchContent ??= FindNamed(_search, "ContentElement");
        if (_searchContent != null) _searchContent.Opacity = _search.Text.Length == 0 ? 0 : 1;
    }

    private static FrameworkElement? FindNamed(DependencyObject parent, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement { Name: var n } element && n == name) return element;
            if (FindNamed(child, name) is { } found) return found;
        }
        return null;
    }

    private Grid BuildResults()
    {
        _pcBox.Background = new SolidColorBrush(PadColors.Field(0.10));
        // High contrast: the box is the window's color, so an edge shows where it is.
        if (PadColors.High)
        {
            _pcBox.BorderBrush = new SolidColorBrush(PadColors.Line(1));
            _pcBox.BorderThickness = new Thickness(1);
        }
        _pcBox.Tag = "solid";
        _pcScroll.Content = _pcRows;
        _pcScroll.ViewChanged += (_, _) => FillPcRows();
        _pcBox.Child = _pcScroll;
        _pcStatus.Children.Add(_pcStatusText);
        _pcStart.Tag = "solid";
        _pcStart.Click += (_, _) =>
        {
            if (Everything.StartNow()) QueuePcSearch(0);
        };
        _pcStatus.Children.Add(_pcStart);
        foreach (StackPanel row in _localRowPanels) _localRows.Children.Add(row);
        _resultsStack.Children.Add(_localHead);
        _resultsStack.Children.Add(_localRows);
        _resultsStack.Children.Add(_pcHead);
        _resultsStack.Children.Add(_pcBox);
        _resultsStack.Children.Add(_pcStatus);
        _resultsStack.Children.Add(_noResults);
        _resultsHost.Children.Add(_resultsStack);
        return _resultsHost;
    }

    private void LayoutResults()
    {
        double width = Math.Min(760, _m.W - 2 * Math.Max(16, _m.GridLeft));
        _resultsHost.Width = width;
        _resultsHost.Margin = new Thickness(0, _m.SearchTop + _m.SearchRow + 24, 0, 0);
        _tilesPerRow = Math.Max(1, (int)(width / ResultCell().Width));
        SizePcBox();
    }

    /// <summary>The This PC box reaches as far down as the tiles above it leave room for.</summary>
    private void SizePcBox()
    {
        int tileRows = (_localCount + _tilesPerRow - 1) / _tilesPerRow;
        // Two heads of 16, the tiles' rows 4 apart, 8 between the parts, and the box's own edge.
        double above = tileRows == 0 ? 0 : 16 + 8 + tileRows * ResultCell().Height + (tileRows - 1) * 4 + 8;
        double most = Math.Max(200, _m.H - (_m.SearchTop + _m.SearchRow + 24) - above - 16 - 8 - 8 - 24);
        if (_pcRowsAt != PcRowHeight)
        {
            // Another text size: every row is placed again at its new height.
            _pcRowsAt = PcRowHeight;
            foreach (PcRow slot in _pcRowPool)
            {
                slot.Row.Height = PcRowHeight;
                slot.Index = -1;
                slot.Result = null;
            }
            if (_pcLast != null) _pcLast.Height = PcLastHeight;
            _pcRows.Height = _pcShown * PcRowHeight + PcLastHeight;
        }
        else if (_pcScroll.MaxHeight == most) return;
        _pcScroll.MaxHeight = most;
        _pcPoolSize = Math.Max(48, 2 * (int)Math.Ceiling(_m.H / PcRowHeight));
        FillPcRows();
    }

    private (double Width, double Height, double Icon) ResultCell()
    {
        double icon = Math.Min(_m.Icon, 64);
        TileText t = ResultText;
        return (Math.Max(112, icon * 1.75), icon + t.Gap + t.Line + 16 * t.Line / Tile.LabelHeight + 2 * t.Pad + 4, icon);
    }

    /// <summary>A result tile's name and spacing: the usual sizes, its line as tall as Windows' text size needs.</summary>
    private TileText ResultText => TileText.For(1, TextK);

    /// <summary>The grid and the results cross-fade in 120 ms.</summary>
    private void ShowResults(bool on, bool animate = true)
    {
        if (on == _resultsShown && animate) return;
        if (on != _resultsShown) Steps.Note(on ? "search" : "search ends");
        _resultsShown = on;
        int ms = animate ? 120 : 0;
        _pagesHost.IsHitTestVisible = !on;
        _dots.IsHitTestVisible = !on;
        if (on)
        {
            _resultsHost.Visibility = Visibility.Visible;
            Motion2.Fade(_pagesHost, 0, ms);
            Motion2.Fade(_dots, 0, ms);
            Motion2.Fade(_resultsHost, 1, ms);
        }
        else
        {
            Motion2.Fade(_pagesHost, _openFolder != null ? 0 : 1, ms);
            Motion2.Fade(_dots, _openFolder != null ? 0 : 1, ms);
            Motion2.Fade(_resultsHost, 0, ms, done: () =>
            {
                if (_resultsShown) return;
                _resultsHost.Visibility = Visibility.Collapsed;
                // Show more may have found thousands.
                _pcResults = new();
                RenderPc(state: null);
            });
            LogGivenUp();
            _pcVersion++;
            _pcRunning = false;
            _pcTimer?.Stop();
        }
    }

    private void OnSearchChanged()
    {
        string text = _search.Text;
        if (!IsOpen && text.Length > 0) return;
        if (Editing && text.Length > 0) CloseEditor();
        if (_openFolder != null && text.Length > 0) CloseFolder();
        if (text.Trim().Length == 0)
        {
            ShowResults(false);
            return;
        }
        LogGivenUp();
        _showMore = false;
        // From the first letter, so a stopped Everything has a head start before This PC needs it.
        if (_board.Settings.ThisPc) Everything.EnsureRunning();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        ShowResults(true);
        ShowLocal(text);
        _lastLocalMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (_lastLocalMs > 100) FrameLog.Search($"the Launchpad items took {_lastLocalMs:0} ms");
        _pcAskedAt = Environment.TickCount64;
        _pcLoadingBefore = Everything.LoadingMs;
        QueuePcSearch(0);
    }

    /// <summary>For the log: the text changed, or the results went, while This PC had kept Gu waiting.</summary>
    private void LogGivenUp()
    {
        if (_pcRunning && Environment.TickCount64 - _pcAskedAt > 1000) LogPc("given up after");
    }

    private void LogPc(string what) =>
        FrameLog.Search($"This PC {what} {Environment.TickCount64 - _pcAskedAt} ms, Everything loading for {Everything.LoadingMs - _pcLoadingBefore} of them{(Everything.IsRunning ? "" : ", not running")}");

    /// <summary>This PC from two letters, or one Chinese character, as soon as the text changes. Queries for text that has changed since are skipped, so there is no need to wait for typing to pause.</summary>
    private void QueuePcSearch(int ms)
    {
        string text = _search.Text.Trim();
        int version = ++_pcVersion;
        _pcTimer?.Stop();
        bool wanted = _board.Settings.ThisPc && (text.Length >= 2 || text.Any(NameKey.IsChinese));
        if (!wanted)
        {
            _pcResults = new();
            _pcRunning = false;
            RenderPc(state: null);
            return;
        }
        _pcRunning = true;
        _pcTimer = After(ms, () => SearchPc(text, version));
    }

    private async void SearchPc(string text, int version)
    {
        if (version != _pcVersion) return;
        try
        {
            if (!Everything.IsRunning)
            {
                // Launchpad starts Everything itself and asks again once its window is there.
                if (Everything.EnsureRunning())
                {
                    RenderPc(state: "Loading");
                    QueuePcSearch(150);
                    return;
                }
                _pcRunning = false;
                LogPc("not answered after");
                RenderPc(state: Everything.ExePath() == null ? "NotInstalled" : "NotRunning");
                return;
            }
            Task<List<Ranked>?> search = Ranker.SearchAsync(text, _board.Settings, () => version != _pcVersion, PathsAbove());
            // Rows of the text before stay until the new ones come, but not for long: a line says it works.
            if (await Task.WhenAny(search, Task.Delay(400)) != search && version == _pcVersion) RenderPc(state: "Loading");
            List<Ranked>? found = await search;
            if (version != _pcVersion) return;
            if (found == null && !Everything.Refused && Everything.IsRunning && Environment.TickCount64 - _pcAskedAt < 30_000)
            {
                // Busy, or started again meanwhile: asked again until it answers.
                RenderPc(state: "Loading");
                QueuePcSearch(500);
                return;
            }
            _pcRunning = false;
            if (found == null)
            {
                LogPc("not answered after");
                RenderPc(state: Everything.Refused ? "NotAnswering" : "NotRunning");
                return;
            }
            if (Environment.TickCount64 - _pcAskedAt > 500) LogPc("answered after");
            _pcResults = found;
            _pcShownFor = version;
            RenderPc(state: "");
        }
        catch (Exception e)
        {
            ThisApp.Log($"this pc: {e}");
            if (version != _pcVersion) return;
            _pcRunning = false;
            RenderPc(state: "NotRunning");
        }
    }

    /// <summary>What the Launchpad section shows isn't shown again under This PC; left out while the rows are chosen, so they still fill up.</summary>
    private HashSet<string> PathsAbove() => new(_localPaths, StringComparer.OrdinalIgnoreCase);

    private readonly List<string> _localPaths = new();

    /// <summary>
    /// The Launchpad section, from the first letter: names, full pinyin and initials, including items
    /// inside folders, ordered by Match × (1 + You). Up to two rows of tiles.
    /// </summary>
    private void ShowLocal(string text)
    {
        HashSet<string> hidden = new(_board.Layout.Hidden, StringComparer.OrdinalIgnoreCase);
        HashSet<string> placed = new(_board.AllPlacedIds(), StringComparer.OrdinalIgnoreCase);
        List<(Item Item, double Score)> hits = new();
        foreach (Item item in _board.Items.Values)
        {
            if (hidden.Contains(item.Id) || !placed.Contains(item.Id)) continue;
            double match = Match.Score(text, item.Key);
            if (match <= 0) continue;
            hits.Add((item, match * (1 + Usage.You(item.Id, text))));
        }
        List<Item> top = hits.OrderByDescending(h => h.Score).ThenBy(h => h.Item.Name.Length).Take(_tilesPerRow * 2).Select(h => h.Item).ToList();
        _localPaths.Clear();
        _localPaths.AddRange(top.Where(i => i.Path != null).Select(i => i.Path!));
        _tileEntries.Clear();
        foreach (StackPanel panel in _localRowPanels)
        {
            foreach (UIElement old in panel.Children)
                if (old is Tile shown) shown.Selected = false;
            panel.Children.Clear();
        }
        (double cellW, double cellH, double icon) = ResultCell();
        int index = 0;
        foreach (Item item in top)
        {
            string? folderId = _board.FolderOf(item.Id);
            string? folderName = folderId != null ? _board.Folder(folderId)?.Name : null;
            Tile tile = ResultTile(item.Id);
            // Built again only when its size or look changed. Decoded at the grid's size, so the
            // result shares the grid's picture instead of keeping a smaller copy of its own.
            string look = $"{cellW}|{cellH}|{icon}|{_m.Icon}|{ResultText}|{_board.Settings.Icons}|{AppIcons.Key}|{item.Name}|{item.Icon?.File}|{_board.LookKey(item.Id)}|{item.Missing}|{_board.IsNew(item.Id)}|{folderName}|{FolderLook(item)}";
            if (tile.Tag as string != look)
            {
                tile.Build(_board, item, cellW, cellH, icon, cellW - 12, Plain, _m.Scale, folderName, decodeAs: _m.Icon, text: ResultText);
                tile.Tag = look;
            }
            _localRowPanels[Math.Min(1, index / _tilesPerRow)].Children.Add(tile);
            Item target = item;
            _tileEntries.Add(new TileEntry(tile, ctrl =>
            {
                if (ctrl) OpenLocation(target);
                else Launch(target, _search.Text);
            }));
            index++;
        }
        _localCount = top.Count;
        _localHead.Text = "Launchpad";
        _localHead.Visibility = _localRows.Visibility = top.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SizePcBox();
        UpdateNoResults();
        Select(EntryCount > 0 ? 0 : -1);
    }

    /// <summary>The result tile for an item, made the first time it is a result.</summary>
    private Tile ResultTile(string id)
    {
        if (_resultTiles.TryGetValue(id, out Tile? tile)) return tile;
        tile = new Tile(id);
        tile.Block.Tag = "solid";
        Tile t = tile;
        tile.Block.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (e.GetCurrentPoint(null).Properties.IsLeftButtonPressed && !_closing) Press(t);
        };
        void LetGo(object sender, PointerRoutedEventArgs e)
        {
            // Opening: it stays dark until the Launchpad has closed.
            if (_pressed == t && !_closing) Press(null);
        }
        tile.Block.PointerReleased += LetGo;
        tile.Block.PointerExited += LetGo;
        tile.Block.PointerCanceled += LetGo;
        tile.Block.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (_board.Get(t.Id) is not { } item) return;
            Launch(item, _search.Text);
        };
        tile.Block.RightTapped += (_, e) =>
        {
            e.Handled = true;
            ShowItemMenu(t, e.GetPosition(t.Block));
        };
        _resultTiles[id] = tile;
        return tile;
    }

    /// <summary>Draws the This PC section: 15 rows, or all after Show more, and a last row with Show more and Open in Everything.</summary>
    private void RenderPc(string? state)
    {
        EnsurePcLastRow();
        _pcHead.Text = Strings.Get("ThisPC");
        if (state != "")
        {
            // One line instead of rows: Loading while Everything starts, or why there is nothing.
            _pcShown = 0;
            FillPcRows();
            _pcBox.Visibility = Visibility.Collapsed;
            bool line = state != null;
            _pcHead.Visibility = _pcStatus.Visibility = line ? Visibility.Visible : Visibility.Collapsed;
            _pcStatusText.Text = Strings.Get(state switch
            {
                "Loading" => "Loading",
                "NotInstalled" => "EverythingNotInstalled",
                "NotAnswering" => "EverythingNotAnswering",
                _ => "EverythingNotRunning",
            });
            _pcStart.Content = Strings.Get("Start");
            _pcStart.Visibility = state == "NotRunning" && Everything.ExePath() != null ? Visibility.Visible : Visibility.Collapsed;
            UpdateNoResults();
            ClampSelection();
            return;
        }
        _pcStatus.Visibility = Visibility.Collapsed;
        _pcShown = _showMore ? _pcResults.Count : Math.Min(_pcResults.Count, Ranker.FirstRows);
        _pcRows.Height = _pcShown * PcRowHeight + PcLastHeight;
        if (!_showMore) _pcScroll.ChangeView(null, 0, null, true);
        FillPcRows();
        // The last row: Show more on the left when there is more, Open in Everything on the right.
        ((TextBlock)_pcMore!.Child).Text = Strings.Get("ShowMore");
        ((TextBlock)_pcEverything!.Child).Text = Strings.Get("OpenInEverything");
        _pcMore.Visibility = _pcResults.Count > _pcShown ? Visibility.Visible : Visibility.Collapsed;
        _pcHead.Visibility = _pcBox.Visibility = Visibility.Visible;
        UpdateNoResults();
        ClampSelection();
    }

    /// <summary>
    /// Puts the results in view, and some above and below, into the rows made for them, each at its
    /// place in the list: Show more can list thousands. A row made once shows result after result.
    /// </summary>
    private void FillPcRows()
    {
        int size = Math.Min(_pcShown, _pcPoolSize), first = 0;
        if (_pcShown > size)
        {
            int spare = Math.Max(0, (size - (int)(_pcScroll.ViewportHeight / PcRowHeight)) / 2);
            first = Math.Clamp((int)(_pcScroll.VerticalOffset / PcRowHeight) - spare, 0, _pcShown - size);
        }
        while (_pcRowPool.Count < size) NewPcRow();
        HashSet<string> wanted = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _pcRowPool.Count; i++)
        {
            PcRow slot = _pcRowPool[i];
            if (i >= size)
            {
                if (slot.Index < 0) continue;
                slot.Row.Visibility = Visibility.Collapsed;
                slot.Highlight.Background = null;
                slot.Result = null;
                slot.Index = -1;
                continue;
            }
            // Result i, or the one a whole number of pools further that is in view, so that scrolling
            // by one row fills one row again.
            int index = first + ((i - first) % size + size) % size;
            Ranked r = _pcResults[index];
            if (slot.Index != index || !ReferenceEquals(slot.Result, r)) FillPcRow(slot, index, r);
            if (slot.Icon.Tag is string icon) wanted.Add(icon);
        }
        lock (_iconsAsked) _iconsWanted = wanted;
    }

    private void FillPcRow(PcRow slot, int index, Ranked r)
    {
        Hit hit = r.Hit;
        slot.Result = r;
        if (slot.Index != index)
        {
            slot.Index = index;
            slot.Row.Margin = new Thickness(0, index * PcRowHeight, 0, 0);
        }
        LoadSmallIcon(hit, slot.Icon);
        slot.Name.Text = hit.Name;
        slot.Folder.Text = ShortFolder(hit.Folder);
        slot.Breakdown.Text = $"{r.Match:0} × {r.Bracket:0.00} (you {r.You:0.0} · new {r.Recent:0.0} · place {r.Place:0.00} · kind {r.Kind:0.0}) = {r.Score:0}";
        slot.Breakdown.Visibility = _showScores ? Visibility.Visible : Visibility.Collapsed;
        slot.Kind.Text = KindOf(hit);
        slot.Highlight.Background = _tileEntries.Count + index == _entryIndex ? SelectedBrush : null;
        slot.Row.Visibility = Visibility.Visible;
    }

    private void OpenInEverything()
    {
        Everything.OpenWindow(_search.Text);
        Close(returnFocus: false);
    }

    /// <summary>The last row, made once: Show more and Open in Everything.</summary>
    private void EnsurePcLastRow()
    {
        if (_pcLast != null) return;
        Grid last = new() { Height = PcLastHeight, VerticalAlignment = VerticalAlignment.Bottom, Tag = "solid" };
        last.ColumnDefinitions.Add(new ColumnDefinition());
        last.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Border more = TextCell("", HorizontalAlignment.Left);
        more.Tapped += (_, e) =>
        {
            e.Handled = true;
            ExpandPc();
        };
        last.Children.Add(more);
        Border everything = TextCell("", HorizontalAlignment.Right);
        Grid.SetColumn(everything, 1);
        everything.Tapped += (_, e) =>
        {
            e.Handled = true;
            OpenInEverything();
        };
        last.Children.Add(everything);
        _pcRows.Children.Add(last);
        _pcLast = last;
        _pcMore = more;
        _pcEverything = everything;
    }

    /// <summary>
    /// Show more, once: every candidate. The first rows stay as they are and the rest follow in order,
    /// a few hundredths of a second to three tenths later. Open in Everything has what is beyond the
    /// 2,000 of each query.
    /// </summary>
    private async void ExpandPc()
    {
        // The rows are of the text before: the new ones are on their way, with a Show more of their own.
        if (_showMore || _pcShownFor != _pcVersion) return;
        int version = _pcVersion;
        _showMore = true;
        RenderPc("");
        try
        {
            string text = _search.Text.Trim();
            List<Ranked>? all = await Ranker.SearchAsync(text, _board.Settings, () => version != _pcVersion, PathsAbove(), all: true);
            if (all == null || version != _pcVersion) return;
            HashSet<string> listed = new(_pcResults.Select(r => r.Hit.FullPath), StringComparer.OrdinalIgnoreCase);
            List<Ranked> rows = new(_pcResults);
            rows.AddRange(all.Where(r => !listed.Contains(r.Hit.FullPath)));
            _pcResults = rows;
            RenderPc("");
        }
        catch (Exception e)
        {
            ThisApp.Log($"show more: {e}");
        }
    }

    private static Border TextCell(string text, HorizontalAlignment align) => new()
    {
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(10, 0, 10, 0),
        HorizontalAlignment = align,
        Background = new SolidColorBrush(Colors.Transparent),
        Tag = "solid",
        Child = new TextBlock { Text = text, FontSize = 13, Foreground = new SolidColorBrush(Muted), VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>A new This PC row for the pool.</summary>
    private void NewPcRow()
    {
        Grid row = new() { Height = PcRowHeight, VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 0, 10, 0), ColumnSpacing = 10, Tag = "solid", Background = new SolidColorBrush(Colors.Transparent) };
        Border highlight = new() { CornerRadius = new CornerRadius(6), Margin = new Thickness(-10, 0, -10, 0) };
        Grid.SetColumnSpan(highlight, 4);
        row.Children.Add(highlight);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Image icon = new() { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(icon);
        // The name keeps its width; the folder beside it shortens with "…" when the row is full.
        Grid name = new() { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
        name.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        name.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock title = new() { FontSize = 14, Foreground = new SolidColorBrush(PadColors.Text), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 };
        name.Children.Add(title);
        TextBlock folder = new() { FontSize = 12, Foreground = new SolidColorBrush(Muted), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(folder, 1);
        name.Children.Add(folder);
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        TextBlock breakdown = new()
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = new SolidColorBrush(Muted),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        Grid.SetColumn(breakdown, 2);
        row.Children.Add(breakdown);
        TextBlock kind = new() { FontSize = 12, Foreground = new SolidColorBrush(Muted), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(kind, 3);
        row.Children.Add(kind);
        PcRow slot = new() { Row = row, Highlight = highlight, Icon = icon, Name = title, Folder = folder, Breakdown = breakdown, Kind = kind };
        row.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (slot.Result is { } r) OpenPc(r, location: false);
        };
        row.RightTapped += (_, e) =>
        {
            e.Handled = true;
            if (slot.Result is not { } r) return;
            ShowPcMenu(r, row, e.GetPosition(row), () => OpenPc(r, location: false), () => OpenPc(r, location: true));
        };
        row.PointerPressed += (_, e) => e.Handled = true;
        _pcRows.Children.Add(row);
        _pcRowPool.Add(slot);
    }

    private static string ShortFolder(string folder)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return folder.StartsWith(profile + "\\", StringComparison.OrdinalIgnoreCase) ? folder[(profile.Length + 1)..] : folder;
    }

    private static string KindOf(Hit hit)
    {
        if (hit.IsFolder) return Strings.Get("Folder");
        string ext = Path.GetExtension(hit.Name).ToLowerInvariant();
        string? word = ext switch
        {
            ".doc" or ".docx" or ".odt" or ".rtf" => "Document",
            ".xls" or ".xlsx" or ".csv" or ".ods" => "Spreadsheet",
            ".ppt" or ".pptx" or ".odp" => "Presentation",
            ".pdf" => null,
            ".txt" or ".md" => "TextFile",
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".heic" or ".bmp" or ".svg" => "Image",
            ".mp3" or ".wav" or ".flac" or ".m4a" or ".ogg" => "Audio",
            ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" => "Video",
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" => "Archive",
            ".exe" or ".lnk" or ".msi" => "Program",
            _ => null,
        };
        if (word != null) return Strings.Get(word);
        return ext.Length > 1 ? ext[1..].ToUpperInvariant() : "";
    }

    /// <summary>
    /// File icons come from a cache of at most 500: one per kind of file, from Windows' icons by type,
    /// and one per file for programs, shortcuts and icons, which each have their own.
    /// </summary>
    private void LoadSmallIcon(Hit hit, Image image)
    {
        string ext = Path.GetExtension(hit.Name).ToLowerInvariant();
        bool own = !hit.IsFolder && ext is ".exe" or ".lnk" or ".ico" or ".url";
        string key = hit.IsFolder ? "<folder>" : own ? hit.FullPath : ext;
        image.Tag = key;
        if (_smallIcons.TryGetValue(key, out ImageSource? known))
        {
            image.Source = known;
            return;
        }
        image.Source = null;
        lock (_iconsAsked)
        {
            if (!_iconsAsked.Add(key)) return;
            _iconsWanted.Add(key);
        }
        int pixels = (int)Math.Round(20 * _m.Scale);
        string path = hit.FullPath;
        bool folder = hit.IsFolder;
        ShellThread.PostIcon(() =>
        {
            Icons.Bgra? picture = null;
            bool wanted;
            lock (_iconsAsked) wanted = _iconsWanted.Contains(key);
            // Scrolled past or typed over since: not read from the disk.
            if (wanted) picture = own ? Icons.Small(path, pixels) ?? Icons.ForType(ext, false) : Icons.ForType(ext, folder);
            lock (_iconsAsked) _iconsAsked.Remove(key);
            if (picture == null) return;
            DispatcherQueue.Post(() =>
            {
                WriteableBitmap bitmap = new(picture.Width, picture.Height);
                using (Stream s = bitmap.PixelBuffer.AsStream()) s.Write(picture.Pixels);
                bitmap.Invalidate();
                if (_smallIcons.Count >= 500) _smallIcons.Clear();
                _smallIcons[key] = bitmap;
                // Every row that shows this file or kind of file by now.
                foreach (PcRow slot in _pcRowPool)
                    if (slot.Icon.Tag as string == key) slot.Icon.Source = bitmap;
            });
        });
    }

    private void OpenPc(Ranked r, bool location)
    {
        string path = r.Hit.FullPath;
        if (location) Apps.ShowInFolder(path);
        else
        {
            Apps.Launch("path:" + path, null, admin: false);
            Usage.Opened(path, _search.Text);
            Everything.CountRun(path);
        }
        Close(returnFocus: false);
    }

    private void UpdateNoResults()
    {
        bool none = _localCount == 0 && _pcResults.Count == 0 && !_pcRunning && _pcStatus.Visibility != Visibility.Visible;
        _noResults.Text = Strings.Get("NoResults");
        _noResults.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        if (none) _pcBox.Visibility = _pcHead.Visibility = Visibility.Collapsed;
    }

    /// <summary>Show more, when it is there.</summary>
    private bool MoreListed => _pcMore?.Visibility == Visibility.Visible;

    private int EntryCount => _tileEntries.Count + (_pcBox.Visibility == Visibility.Visible ? _pcShown + (MoreListed ? 1 : 0) + 1 : 0);

    /// <summary>What is at a place among the results, and which tile or row it is.</summary>
    private (EntryKind Kind, int At) EntryAt(int index)
    {
        if (index < 0 || index >= EntryCount) return (EntryKind.None, -1);
        if (index < _tileEntries.Count) return (EntryKind.Tile, index);
        index -= _tileEntries.Count;
        if (index < _pcShown) return (EntryKind.Row, index);
        return (index == _pcShown && MoreListed ? EntryKind.More : EntryKind.Everything, -1);
    }

    private void ClampSelection()
    {
        if (EntryCount == 0) Select(-1);
        else Select(Math.Clamp(_entryIndex < 0 ? 0 : _entryIndex, 0, EntryCount - 1));
    }

    private void Select(int index)
    {
        _entryIndex = index;
        (EntryKind kind, int at) = EntryAt(index);
        for (int i = 0; i < _tileEntries.Count; i++) _tileEntries[i].Tile.Selected = kind == EntryKind.Tile && i == at;
        foreach (PcRow slot in _pcRowPool) slot.Highlight.Background = kind == EntryKind.Row && slot.Index == at ? SelectedBrush : null;
        if (_pcMore != null) _pcMore.Background = kind == EntryKind.More ? SelectedBrush : ClearBrush;
        if (_pcEverything != null) _pcEverything.Background = kind == EntryKind.Everything ? SelectedBrush : ClearBrush;
    }

    /// <summary>Arrow keys move through both sections: left and right along the tiles, up and down between rows.</summary>
    private void MoveResult(VirtualKey key)
    {
        int count = EntryCount;
        if (count == 0) return;
        int tiles = _tileEntries.Count;
        int at = Math.Max(0, _entryIndex);
        int next = at;
        bool onTile = at < tiles;
        switch (key)
        {
            case VirtualKey.Left:
                next = at - 1;
                break;
            case VirtualKey.Right:
                next = at + 1;
                break;
            case VirtualKey.Down:
                next = onTile ? (at + _tilesPerRow < tiles ? at + _tilesPerRow : tiles) : at + 1;
                break;
            case VirtualKey.Up:
                next = onTile ? at - _tilesPerRow : at == tiles ? Math.Max(0, (tiles - 1) / _tilesPerRow * _tilesPerRow) : at - 1;
                if (!onTile && at == tiles && tiles == 0) next = at;
                break;
        }
        if (next < 0 || next >= count) return;
        Select(next);
        (EntryKind kind, int row) = EntryAt(next);
        if (kind is EntryKind.More or EntryKind.Everything) _pcScroll.ChangeView(null, _pcScroll.ScrollableHeight, null, true);
        else if (kind == EntryKind.Row)
        {
            double top = row * PcRowHeight, bottom = top + PcRowHeight;
            if (top < _pcScroll.VerticalOffset) _pcScroll.ChangeView(null, top, null, true);
            else if (bottom > _pcScroll.VerticalOffset + _pcScroll.ViewportHeight) _pcScroll.ChangeView(null, bottom - _pcScroll.ViewportHeight, null, true);
        }
    }

    private void ActivateResult(bool ctrl)
    {
        (EntryKind kind, int at) = EntryAt(_entryIndex);
        switch (kind)
        {
            case EntryKind.Tile:
                _tileEntries[at].Activate(ctrl);
                break;
            case EntryKind.Row:
                // Enter on a row from the search before the text changed would open something for the old text
                // (a review's finding): it does nothing until the new rows are there. A click opens what was aimed at.
                if (_pcShownFor == _pcVersion) OpenPc(_pcResults[at], ctrl);
                break;
            case EntryKind.More:
                ExpandPc();
                break;
            case EntryKind.Everything:
                OpenInEverything();
                break;
        }
    }

    /// <summary>Holding Alt shows each row's score, part by part.</summary>
    private void ShowBreakdown(bool on)
    {
        _showScores = on;
        foreach (PcRow slot in _pcRowPool) slot.Breakdown.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }
}
