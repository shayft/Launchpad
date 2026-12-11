using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using PersonalApps;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;

namespace Launchpad.Pad;

/// <summary>
/// The search bar (Gu, 4 Dec 2026): Left Alt tapped twice, or a shortcut of its own, opens a field in
/// the upper middle of the screen over whatever is in front, and what is typed finds the Launchpad's
/// items, Windows Settings pages and This PC, in one order from the surest match down (see BarRows). It is
/// the design system's Launcher: 600 wide, a 52 field, 44 rows with the kind of thing at the right, frosted
/// glass. Its rows show no Enter key (Gu, 5 Dec 2026). On top, a row searches the web in Chrome for what was
/// typed, chosen only when nothing else is listed or nothing listed is sure (Gu, 5 and 8 Dec 2026);
/// Shift+Enter searches with it at once. Under it, six results in view and up to 30 by scrolling (Gu, 8 Dec
/// 2026); files no one opens by hand are never listed (see Places.Never). Up and Down move, Enter opens,
/// Ctrl+Enter opens the location in File Explorer, Esc clears and then closes; so do Left Alt twice
/// again, a click elsewhere and opening something. The keyboard goes back to the window that had it.
///
/// Websites (Gu, 8 Dec 2026; see Websites): a typed web address makes the top row open it, chosen. The best
/// site from Chrome's history and bookmarks that begins with what was typed shows in grey after it, as in
/// Chrome; Tab fills it in, which makes it a typed address, and Enter then opens it. Enter without Tab opens
/// the chosen row as before.
///
/// Made once and kept: closed, it is cloaked like the Launchpad (not drawn, no clicks), so it opens at
/// once. Rows are made once too and filled in again for each keystroke, as WinUI keeps what it drew
/// for every element it was given.
///
/// Nothing on it moves (Gu, 5 Dec 2026: it seemed to appear twice, and the list to refresh at each
/// letter; a recording showed why). It appears whole, with no arrival motion, which had hidden the
/// field again two frames after it showed. Its frosted glass is Windows' own (DWM's acrylic), drawn at
/// once at any size, where WinUI's left the new part black for 3 to 6 frames each time the bar grew.
/// Its rows are its own rather than Windows' list, whose rows slid and faded in and whose selection
/// grew in again at each letter. And each letter changes it once: the rows wait up to 0.1 s for This
/// PC's answer (usually 65 ms) instead of showing the Launchpad's items and changing again.
/// </summary>
internal sealed partial class SearchBar : Window
{
    private const double BarWidth = 600, FieldHeight = 52, RowHeight = 44, IconSize = 28;
    /// <summary>Rows made: the web search's and every result's (see BarRows).</summary>
    private const int MaxRows = 1 + BarRows.Most;
    /// <summary>Asked of the Launchpad's items and of Settings pages for each letter.</summary>
    private const int LocalMost = 12, SettingsMost = 5;
    /// <summary>The edge's colours, as Windows takes them (0x00BBGGRR).</summary>
    private const int EdgeDark = 0x00606060, EdgeLight = 0x00B4B4B4;
    /// <summary>Windows' Settings app: its icon on the rows of Settings pages.</summary>
    private const string SettingsApp = "app:windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
    /// <summary>Chrome: its icon on the row that searches the web.</summary>
    private const string ChromeApp = "app:Chrome";

    private readonly Board _board;
    private readonly Func<double> _gridIcon;
    private readonly Grid _root = new();
    private readonly StackPanel _body = new();
    private readonly TextBox _query = new();
    private readonly Border _divider = new();
    private readonly StackPanel _list = new() { Padding = new Thickness(0, 2, 0, 2) };
    /// <summary>The results under the web search's row: six in view, the rest by scrolling.</summary>
    private readonly ScrollViewer _scroller = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        HorizontalScrollMode = ScrollMode.Disabled,
        ZoomMode = ZoomMode.Disabled,
        IsTabStop = false,
    };
    private readonly StackPanel _results = new();
    private readonly List<Row> _rows = new();
    /// <summary>The chosen row, or -1.</summary>
    private int _selected = -1;
    /// <summary>The text changed and the rows don't show it yet (they wait a moment for This PC).</summary>
    private bool _textChanged;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _hold;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _giveBack;
    /// <summary>The rows the window is sized for, at what scale, and how much bigger the window is than its inside.</summary>
    private int _sizedRows = -1;
    private double _sizedScale;
    private SizeInt32 _frame;
    private readonly PcQuery _pc;
    private List<LocalSearch.Found> _local = new();
    private List<SettingsPages.Found> _settings = new();
    private List<Ranked> _pcFound = new();
    /// <summary>
    /// The text the top row searches the web for (Gu, 5 Dec 2026), or null with nothing typed. The row is
    /// never the chosen one by itself while others are listed: Up reaches it, or a click.
    /// </summary>
    private string? _web;
    /// <summary>Chrome's program, looked for at each opening; null where it isn't installed (the default browser searches).</summary>
    private string? _chrome;
    /// <summary>What was typed is a web address (8 Dec 2026): the address the top row opens, or null.</summary>
    private string? _address;
    /// <summary>The site shown in grey after what was typed (Gu, 8 Dec 2026), or null. Tab fills it in.</summary>
    private Websites.Site? _guess;
    /// <summary>The grey rest of the guessed site, over the field just after the typed text.</summary>
    private readonly TextBlock _rest = new() { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.NoWrap, Visibility = Visibility.Collapsed };
    private Grid _field = null!;
    /// <summary>Sites' icons from Chrome, decoded once each; null for one that couldn't be.</summary>
    private readonly Dictionary<string, BitmapImage?> _siteIcons = new(StringComparer.Ordinal);
    /// <summary>Up or Down chose a row since the last letter: the choice stays where it was put.</summary>
    private bool _moved;
    /// <summary>The This PC rows are of the text before: the new ones are on their way.</summary>
    private bool _pcStale;
    /// <summary>Enter on a This PC row of the text before: it opens what comes in its place.</summary>
    private bool _pickPending, _pickCtrl;
    private readonly List<object> _targets = new();
    private nint _previous;
    private long _openedAt;
    private readonly Dictionary<string, (string Look, FrameworkElement Icon, string[] Keys)> _itemIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageSource> _fileIcons = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Row
    {
        public required BarRow Item;
        public required Border Highlight, Chosen, Bar;
        public bool Hovered;
        public required Grid Icon;
        public required Image FileIcon;
        public required TextBlock Name, Folder, Kind;
        /// <summary>The Settings app's icon for this row, made when first needed: an icon is in one row at a time.</summary>
        public FrameworkElement? SettingsIcon;
        public string? SettingsLook;
        /// <summary>The same for Chrome's icon, on the row that searches the web.</summary>
        public FrameworkElement? WebIcon;
        public string? WebLook;
        /// <summary>The decoded pictures the two icons above show (see Plates.Keep).</summary>
        public string[] SettingsKeys = Array.Empty<string>(), WebKeys = Array.Empty<string>();
        /// <summary>A site's own icon, on the row that opens a typed address.</summary>
        public Image? SiteIcon;
    }

    /// <summary>The decoded pictures the bar's icons show or keep for later (see Plates.Keep).</summary>
    internal IEnumerable<string> PictureKeysInUse() =>
        _itemIcons.Values.SelectMany(i => i.Keys).Concat(_rows.SelectMany(r => r.SettingsKeys.Concat(r.WebKeys)));

    /// <param name="gridIcon">The grid's icon size: icons are decoded as that, sharing the grid's pictures.</param>
    public SearchBar(Board board, Func<double> gridIcon)
    {
        _board = board;
        _gridIcon = gridIcon;
        Title = "Launchpad search";
        Content = _root;
        Build();
        Floating.Setup(this, _root, glass: false, closeOnClickAway: false);
        // Windows' own acrylic behind a see-through WinUI window: drawn by Windows at once at any size.
        SystemBackdrop = new ClearBackdrop();
        Margins all = new() { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(Handle, ref all);
        int acrylic = 3;
        Native.DwmSetWindowAttribute(Handle, 38, ref acrylic, sizeof(int));
        _pc = new PcQuery(DispatcherQueue, () => _board.Settings, Above, "Search bar, This PC");
        _pc.Answered += OnPcAnswered;
        // A close request (Alt+F4) only closes the bar, as Esc does, and its window stays for the next time: closed for
        // real, Left Alt twice did nothing until Launchpad started again (7 Dec 2026). Quit closes it for real.
        AppWindow.Closing += (_, args) =>
        {
            if (Quitting) return;
            args.Cancel = true;
            Close(returnFocus: true);
        };
        Activated += (_, e) =>
        {
            // Clicked away. Not in its first moments: a window that couldn't come forward hears this at once.
            if (e.WindowActivationState == WindowActivationState.Deactivated && IsOpen && !_comingForward && Environment.TickCount64 - _openedAt > 150)
                Close(returnFocus: false);
        };
    }

    public bool IsOpen { get; private set; }

    /// <summary>Set by Quit: while WinUI takes the windows down, the bar does nothing more with its own (see PadWindow.Close).</summary>
    public bool Quitting { get; set; }

    private nint Handle => Floating.Handle(this);

    private static T Res<T>(string key) => (T)Application.Current.Resources[key];

    private void Build()
    {
        Grid field = new() { Height = FieldHeight, Padding = new Thickness(16, 0, 16, 0), ColumnSpacing = 12 };
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        field.ColumnDefinitions.Add(new ColumnDefinition());
        // A text glyph with the caption style, so its colour follows the bar's theme.
        TextBlock glyph = new() { Style = Res<Style>("PaCaption"), Text = Glyphs.Search, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
        field.Children.Add(glyph);
        _query.Style = Res<Style>("PaBareTextBox");
        foreach (string key in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" })
            _query.Resources[key] = new SolidColorBrush(Colors.Transparent);
        _query.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        _query.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        _query.PlaceholderText = Strings.Get("Search");
        AutomationProperties.SetName(_query, Strings.Get("Search"));
        _query.TextChanged += (_, _) => Search();
        _query.SelectionChanged += (_, _) => ShowGuess();
        Grid.SetColumn(_query, 1);
        field.Children.Add(_query);
        // The guessed site's rest, in the caption's grey at the field's size, laid over the field (see ShowGuess).
        _rest.Style = Res<Style>("PaCaption");
        _rest.FontSize = _query.FontSize;
        _rest.LineHeight = 0;
        Grid.SetColumn(_rest, 1);
        field.Children.Add(_rest);
        _field = field;
        _body.Children.Add(field);

        _divider.Style = Res<Style>("PaDivider");
        _divider.Visibility = Visibility.Collapsed;
        _body.Children.Add(_divider);

        // The web search's row, then the results in their scroller; shown or not, the chosen one with the design's
        // neutral highlight and accent bar.
        _list.Visibility = Visibility.Collapsed;
        _body.Children.Add(_list);
        for (int i = 0; i < MaxRows; i++)
        {
            Row row = NewRow(i);
            _rows.Add(row);
            (i == 0 ? _list : _results).Children.Add(row.Item);
        }
        _scroller.Content = _results;
        _list.Children.Add(_scroller);

        // Thicker glass (Gu, 5 Dec 2026): a tint of the bar's own over Windows' glass, so a white page, a dark
        // window or a busy wallpaper behind changes its colour only a little and the text keeps its contrast.
        _root.Children.Add(new Border { Style = Res<Style>("PaBarTint") });
        _root.Children.Add(_body);
        _root.PreviewKeyDown += OnKey;
    }

    private Row NewRow(int index)
    {
        BarRow item = new(this, index) { Height = RowHeight, Background = new SolidColorBrush(Colors.Transparent), Visibility = Visibility.Collapsed };
        Border highlight = new() { Style = Res<Style>("PaRowHighlight"), Opacity = 0 };
        Border chosen = new() { Style = Res<Style>("PaRowChosen"), Opacity = 0 };
        Border bar = new() { Style = Res<Style>("PaRowBar"), Opacity = 0 };
        item.Children.Add(highlight);
        item.Children.Add(chosen);
        item.Children.Add(bar);
        Grid row = new() { ColumnSpacing = 12, Margin = new Thickness(16, 0, 16, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconSize) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid icon = new() { Width = IconSize, Height = IconSize, VerticalAlignment = VerticalAlignment.Center };
        Image fileIcon = new() { Width = IconSize, Height = IconSize, Stretch = Stretch.Uniform };
        row.Children.Add(icon);
        // The name keeps its width; the folder beside it shortens with "…" when the row is full.
        Grid name = new() { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
        name.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        name.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock title = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 340, VerticalAlignment = VerticalAlignment.Center };
        TextBlock folder = new() { Style = Res<Style>("PaCaption"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(folder, 1);
        name.Children.Add(title);
        name.Children.Add(folder);
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        TextBlock kind = new() { Style = Res<Style>("PaCaption"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(kind, 2);
        row.Children.Add(kind);
        item.Children.Add(row);
        Row made = new() { Item = item, Highlight = highlight, Chosen = chosen, Bar = bar, Icon = icon, FileIcon = fileIcon, Name = title, Folder = folder, Kind = kind };
        item.PointerEntered += (_, _) =>
        {
            made.Hovered = true;
            Mark();
        };
        item.PointerExited += (_, _) =>
        {
            made.Hovered = false;
            Mark();
        };
        item.Tapped += (_, e) =>
        {
            e.Handled = true;
            // Chosen by hand, like Up and Down: the web search's row searches at once.
            _moved = true;
            Choose(index);
            Pick(ctrl: false);
        };
        return made;
    }

    /// <summary>A row, which screen readers and UI Automation see as a list item that is chosen or not.</summary>
    private sealed partial class BarRow : Grid
    {
        public readonly SearchBar Owner;
        public readonly int Index;

        public BarRow(SearchBar owner, int index)
        {
            Owner = owner;
            Index = index;
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed partial class Peer : FrameworkElementAutomationPeer, ISelectionItemProvider
        {
            private readonly BarRow _row;

            public Peer(BarRow row) : base(row) => _row = row;

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

            protected override string GetClassNameCore() => "SearchBarRow";

            protected override object GetPatternCore(PatternInterface pattern) => pattern == PatternInterface.SelectionItem ? this : base.GetPatternCore(pattern);

            public bool IsSelected => _row.Owner._selected == _row.Index;

            public IRawElementProviderSimple SelectionContainer => null!;

            public void AddToSelection() => Select();

            public void RemoveFromSelection()
            {
            }

            public void Select() => _row.Owner.Choose(_row.Index);
        }
    }

    /// <summary>Shown once while cloaked, so WinUI has it all ready for the first open.</summary>
    public void Prepare()
    {
        if (AppWindow.IsVisible) return;
        Look.ApplyTo(_root);
        SizeTo(0);
        Cloak(true);
        AppWindow.Show(false);
    }

    /// <summary>Opens it, or closes it if it is open.</summary>
    public void Toggle(nint previous = 0)
    {
        if (IsOpen) Close(returnFocus: true);
        else Open(previous);
    }

    /// <param name="previous">The window to give the keyboard back to, when the bar opens over the Launchpad: the one the Launchpad had it from.</param>
    public void Open(nint previous = 0)
    {
        if (IsOpen || Quitting || AppWindow is null) return;
        Steps.Note("search bar opens");
        nint before = previous != 0 ? previous : GetForegroundWindow();
        _previous = before != Handle ? before : 0;
        Look.ApplyTo(_root);
        // Windows' acrylic in the bar's theme.
        int dark = _root.ActualTheme == ElementTheme.Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        // A clear edge (Gu, 5 Dec 2026): Windows' own 1 px border, which follows the corners and the size at once,
        // lighter than the glass in dark and darker in light, so the bar stands out from a window of its own colour.
        // High contrast keeps Windows' own.
        int edge = PadColors.High ? unchecked((int)0xFFFFFFFF) : dark == 1 ? EdgeDark : EdgeLight;
        Native.DwmSetWindowAttribute(Handle, 34, ref edge, sizeof(int));
        _query.PlaceholderText = Strings.Get("Search");
        _chrome = Apps.ChromePath();
        // Chrome's sites read again off the window thread when Chrome has changed them (at most every 5 minutes);
        // the first read, about 0.03 s, may land after the first letters.
        if (_board.Settings.Websites) Websites.Refresh(() => DispatcherQueue.TryEnqueue(SitesRead));
        // Moved to the screen under the pointer first, so it is sized at that screen's scale.
        PointInt32 pointer = Floating.Pointer();
        AppWindow.Move(pointer);
        SizeTo(_targets.Count);
        Floating.PlaceUpperMiddle(this, pointer);
        if (!AppWindow.IsVisible)
        {
            Cloak(true);
            AppWindow.Show(true);
        }
        Cloak(false);
        IsOpen = true;
        _openedAt = Environment.TickCount64;
        Activate();
        if (Front.ShellPanelInFront() || !Front.Take(Handle)) KeepTrying();
        else _query.Focus(FocusState.Programmatic);
    }

    /// <summary>True while the bar is shown and still trying to come forward: losing the keyboard then isn't a click away.</summary>
    private bool _comingForward;

    /// <summary>
    /// Windows didn't let it come forward at once (Gu, 11 Dec 2026: "sometimes double click ctrl may stuck and can't
    /// open the search box"; the log had three refusals in a row): one of Windows' own panels in front (Start, search,
    /// notifications) is closed with Esc as by hand, once Ctrl, Shift, Alt and Win are up, and the bar tries again
    /// every 60 ms for 0.7 s. Shown without the keyboard it couldn't be typed into, nor closed by a click elsewhere,
    /// so after that it closes, and what was in front goes to the log.
    /// </summary>
    private void KeepTrying()
    {
        _comingForward = true;
        long start = Environment.TickCount64, lastTry = start;
        bool escSent = false;
        Microsoft.UI.Dispatching.DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(15);
        timer.Tick += (_, _) =>
        {
            long now = Environment.TickCount64;
            if (!IsOpen)
            {
                timer.Stop();
                _comingForward = false;
                return;
            }
            if (Front.ShellPanelInFront())
            {
                if (!escSent && !Front.ModifierHeld())
                {
                    keybd_event(0x1B, 0, 0, 0);
                    keybd_event(0x1B, 0, 2, 0);
                    escSent = true;
                }
            }
            else if (now - lastTry >= 60)
            {
                lastTry = now;
                if (Front.Take(Handle))
                {
                    timer.Stop();
                    _comingForward = false;
                    _openedAt = now;
                    _query.Focus(FocusState.Programmatic);
                    return;
                }
            }
            if (now - start < 700) return;
            timer.Stop();
            _comingForward = false;
            ThisApp.Log($"search bar: Windows didn't let it come forward in 0.7 s, so it closed again (in front: {Front.Describe()})");
            Close(returnFocus: false);
        };
        timer.Start();
    }

    /// <param name="returnFocus">False when what was opened comes forward itself, or something else was clicked.</param>
    public void Close(bool returnFocus)
    {
        if (!IsOpen || Quitting) return;
        IsOpen = false;
        Steps.Note("search bar closes");
        _pc.Stop();
        _hold?.Stop();
        _pickPending = false;
        Cloak(true);
        if (returnFocus) GiveBack();
        else
        {
            // Something was opened but never came forward (or nothing was clicked instead): the keyboard goes back
            // after 2 s, as from the Launchpad. The timer is kept in a field: only in a local, .NET may let it go
            // before it fires, and the keyboard would stay with the hidden bar.
            if (_giveBack == null)
            {
                _giveBack = DispatcherQueue.CreateTimer();
                _giveBack.Interval = TimeSpan.FromSeconds(2);
                _giveBack.IsRepeating = false;
                _giveBack.OnTick(t =>
                {
                    t.Stop();
                    if (!IsOpen) GiveBack();
                });
            }
            _giveBack.Stop();
            _giveBack.Start();
        }
        // Empty for the next time, out of sight.
        _query.Text = "";
    }

    /// <summary>The keyboard back to the window that had it, or to the desktop, if the bar still has it (closed, it is cloaked, and a cloaked window keeps the keyboard).</summary>
    private void GiveBack()
    {
        if (GetForegroundWindow() != Handle) return;
        nint to = _previous;
        if (to == 0 || !IsWindow(to) || !IsWindowVisible(to) || IsIconic(to) || IsCloaked(to)) to = GetShellWindow();
        Native.SetForegroundWindow(to);
    }

    private static bool IsCloaked(nint window) => DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private void Cloak(bool on)
    {
        int value = on ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 13, ref value, sizeof(int));
    }

    /// <summary>The field, then a divider, 2 above and below the rows and 44 a row.</summary>
    private static double HeightFor(int rows) => rows == 0 ? FieldHeight : FieldHeight + 1 + 4 + rows * RowHeight;

    /// <summary>
    /// The window's size for that many rows: changed only when it differs, and in one step (Floating.Resize
    /// takes two, the first one a title bar too tall, which showed as the window growing and shrinking).
    /// </summary>
    private void SizeTo(int rows)
    {
        double scale = Floating.Scale(this);
        if (rows == _sizedRows && scale == _sizedScale) return;
        if (scale != _sizedScale)
        {
            // How much bigger than its inside the window is, at this scale: measured once.
            Floating.Resize(this, BarWidth, HeightFor(rows));
            GetClientRect(Handle, out RectInt32 inside);
            _frame = new SizeInt32(AppWindow.Size.Width - inside.Width, AppWindow.Size.Height - inside.Height);
        }
        else AppWindow.Resize(new SizeInt32((int)Math.Round(BarWidth * scale) + _frame.Width, (int)Math.Round(HeightFor(rows) * scale) + _frame.Height));
        _sizedRows = rows;
        _sizedScale = scale;
    }

    private IReadOnlySet<string> Above() => new HashSet<string>(_local.Where(f => f.Item.Path != null).Select(f => f.Item.Path!), StringComparer.OrdinalIgnoreCase);

    private void Search()
    {
        string text = _query.Text.Trim();
        _moved = false;
        _web = text.Length > 0 ? text : null;
        (_address, _guess) = text.Length > 0 ? Websites.For(text, Sites) : (null, null);
        ShowGuess();
        if (text.Length == 0)
        {
            _local = new();
            _settings = new();
            _pcFound = new();
            _pcStale = false;
            _pc.Stop();
            _hold?.Stop();
            Render(top: true);
            return;
        }
        // Not the Launchpad's own folders (the bar opens things), nor apps no longer installed.
        _local = LocalSearch.Weighed(_board, text, LocalMost, folders: false).Where(f => !(f.Item.Missing && f.Item.Kind == ItemKind.App)).ToList();
        _settings = SettingsPages.Weighed(text, SettingsMost);
        _pcStale = _pcFound.Count > 0;
        _textChanged = true;
        // Answers at once (with nothing) when This PC isn't asked: too short, or off.
        _pc.Ask(text);
        if (!_pc.Running)
        {
            Render(top: true);
            return;
        }
        // One change on screen for each letter: the rows wait up to 0.1 s for This PC's answer.
        if (_hold == null)
        {
            _hold = DispatcherQueue.CreateTimer();
            _hold.Interval = TimeSpan.FromMilliseconds(100);
            _hold.IsRepeating = false;
            _hold.OnTick(h =>
            {
                h.Stop();
                if (!_textChanged) return;
                Render(top: true);
                PickIfWaiting();
            });
        }
        _hold.Stop();
        _hold.Start();
    }

    /// <summary>Chrome's sites, or none with Settings → Search → Website guesses off.</summary>
    private Websites.Known Sites => _board.Settings.Websites ? Websites.Current : Websites.Known.None;

    /// <summary>Chrome's sites were read while the bar was open: the guess and the top row follow at once.</summary>
    private void SitesRead()
    {
        string text = _query.Text.Trim();
        if (!IsOpen || text.Length == 0) return;
        string? was = _address;
        (_address, _guess) = Websites.For(text, Sites);
        ShowGuess();
        if (_address != was && !_textChanged) Render(top: true);
    }

    /// <summary>
    /// The guessed site's rest in grey, just after the typed text, while the cursor is at its end with nothing
    /// selected (Gu, 8 Dec 2026): placed where the field draws its last letter's edge.
    /// </summary>
    private void ShowGuess()
    {
        string typed = _query.Text;
        bool show = _guess != null && typed.Length > 0 && !char.IsWhiteSpace(typed[^1]) && _query.SelectionStart == typed.Length && _query.SelectionLength == 0;
        if (show)
        {
            try
            {
                // The edge is measured inside the field's padding (5 above): without it the grey sat 8 pixels high at 175%.
                Windows.Foundation.Rect edge = _query.GetRectFromCharacterIndex(typed.Length - 1, true);
                Windows.Foundation.Point box = _query.TransformToVisual(_field).TransformPoint(new Windows.Foundation.Point(0, 0));
                double x = _query.Padding.Left + _query.BorderThickness.Left + edge.X, y = box.Y + _query.Padding.Top + _query.BorderThickness.Top + edge.Y;
                // Past the field's end, it would run off the bar.
                show = x < _query.ActualWidth - 24;
                _rest.Text = Websites.Rest(_guess!, typed);
                _rest.Margin = new Thickness(x, y, 0, 0);
                _rest.MaxWidth = Math.Max(0, _query.ActualWidth - x);
            }
            catch (Exception e) when (e is ArgumentException or COMException)
            {
                // The field couldn't say where its text ends (as while an input method composes): no grey this time.
                show = false;
            }
        }
        Visibility v = show ? Visibility.Visible : Visibility.Collapsed;
        if (_rest.Visibility != v) _rest.Visibility = v;
    }

    /// <summary>Enter was pressed before the rows showed what it was meant for: it opens now.</summary>
    private void PickIfWaiting()
    {
        if (!_pickPending) return;
        _pickPending = false;
        Pick(_pickCtrl);
    }

    private void OnPcAnswered(string? state, List<Ranked>? found)
    {
        // "Loading": the rows of the text before stay for now.
        if (state == "Loading") return;
        _hold?.Stop();
        _pcFound = found ?? new();
        _pcStale = false;
        Render(top: _textChanged);
        PickIfWaiting();
    }

    /// <param name="top">Choose the top result (the first row below the web search's), or else keep the choice.</param>
    private void Render(bool top)
    {
        // One order, surest first (see BarRows). Files no one opens by hand are never here; files Gu would never
        // open only when nothing at all was found (see Places).
        List<Ranked> files = Ranker.ForBar(_pcFound, _local.Count > 0 || _settings.Count > 0);
        List<BarRows.Candidate> found = new(_local.Count + _settings.Count + files.Count);
        for (int i = 0; i < _local.Count; i++) found.Add(new(BarRows.From.Local, i, _local[i].Match, _local[i].Use));
        for (int i = 0; i < _settings.Count; i++) found.Add(new(BarRows.From.Settings, i, _settings[i].Match, _settings[i].Use));
        for (int i = 0; i < files.Count; i++) found.Add(new(BarRows.From.Pc, i, files[i].Match, files[i].You + files[i].Recent, files[i].Weak, files[i].Clutter));
        List<BarRows.Row> order = BarRows.Order(_web != null, found);
        _targets.Clear();
        foreach (BarRows.Row row in order)
        {
            _targets.Add(row.Source switch
            {
                BarRows.From.Web => _address != null ? new WebOpen(_address, Websites.Bare(_web!)) : new WebSearch(_web!),
                BarRows.From.Local => _local[row.Index].Item,
                BarRows.From.Settings => _settings[row.Index].Page,
                _ => files[row.Index],
            });
        }
        for (int i = 0; i < _targets.Count; i++)
        {
            if (_targets[i] is WebSearch web) FillWeb(_rows[i], web);
            else if (_targets[i] is WebOpen site) FillSite(_rows[i], site);
            else if (_targets[i] is Item item) FillLocal(_rows[i], item);
            else if (_targets[i] is SettingsPages.Page page) FillSettings(_rows[i], page);
            else FillPc(_rows[i], (Ranked)_targets[i]);
        }
        for (int i = 0; i < _rows.Count; i++)
        {
            Visibility shown = i < _targets.Count ? Visibility.Visible : Visibility.Collapsed;
            if (_rows[i].Item.Visibility != shown) _rows[i].Item.Visibility = shown;
        }
        bool any = _targets.Count > 0;
        _divider.Visibility = _list.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        // The web search is chosen when nothing else is listed or nothing listed is sure, or when Up put the choice there;
        // a typed web address's row always.
        _selected = BarRows.Chosen(_targets.Count, _web != null, top, _selected, _moved, found.Any(BarRows.Sure), _address != null);
        _textChanged = false;
        Mark();
        _scroller.Height = Math.Clamp(_targets.Count - 1, 0, BarRows.InView) * RowHeight;
        if (top) _scroller.ChangeView(null, 0, null, true);
        else Reveal(_selected);
        if (IsOpen) SizeTo(Math.Min(_targets.Count, 1 + BarRows.InView));
    }

    /// <summary>Scrolls the results, at once, so the chosen row is in view (the web search's row always is).</summary>
    private void Reveal(int index)
    {
        if (index < 1) return;
        double top = (index - 1) * RowHeight, bottom = top + RowHeight, view = BarRows.InView * RowHeight, at = _scroller.VerticalOffset;
        if (top < at) _scroller.ChangeView(null, top, null, true);
        else if (bottom > at + view) _scroller.ChangeView(null, bottom - view, null, true);
    }

    private void FillLocal(Row row, Item item)
    {
        row.Name.Text = item.Name;
        string? path = item.Path;
        row.Folder.Text = item.Kind is ItemKind.File or ItemKind.Dir && path != null ? PadWindow.ShortFolder(Path.GetDirectoryName(path) ?? "") : "";
        row.Kind.Text = item.Kind switch
        {
            ItemKind.App => Strings.Get("App"),
            ItemKind.Url => Strings.Get("Link"),
            ItemKind.Dir => Strings.Get("Folder"),
            _ => PadWindow.KindOf(path ?? item.Name, false),
        };
        AutomationProperties.SetName(row.Item, item.Name);
        double scale = Floating.Scale(this);
        bool plain = _board.Settings.Icons == "plain";
        string look = $"{item.Icon?.File}|{_board.LookKey(item.Id)}|{_board.HasOwnPicture(item.Id)}|{plain}|{AppIcons.Key}|{scale}|{_gridIcon()}";
        if (!_itemIcons.TryGetValue(item.Id, out var known) || known.Look != look)
        {
            if (_itemIcons.Count >= 300) _itemIcons.Clear();
            // Decoded at the grid's size, so the bar shares the grid's picture instead of keeping one of its own.
            known = (look, Plates.Make(_board, item, IconSize, plain, scale, Math.Max(IconSize, _gridIcon())), Plates.LastKeys);
            _itemIcons[item.Id] = known;
        }
        ShowIcon(row, known.Icon);
    }

    /// <summary>The row that searches the web: what was typed, "Search in Chrome", and Chrome's icon as the Launchpad shows it.</summary>
    private void FillWeb(Row row, WebSearch web)
    {
        row.Name.Text = web.Text;
        row.Folder.Text = Strings.Get(_chrome != null ? "SearchInChrome" : "SearchTheWeb");
        row.Kind.Text = Strings.Get("Web");
        AutomationProperties.SetName(row.Item, $"{row.Folder.Text}: {web.Text}");
        // The program that will search, for UI Automation: a test presses Enter here only on its stand-in.
        AutomationProperties.SetHelpText(row.Item, _chrome ?? "");
        ShowIcon(row, ChromeIcon(row));
    }

    /// <summary>
    /// The row that opens a typed web address (8 Dec 2026): the address, "Open in Chrome", and the site's own icon
    /// from Chrome, else Chrome's. A site's icon is drawn at its own size up to the row's (most are 16 or 32
    /// pixels), not blown up to a blur.
    /// </summary>
    private void FillSite(Row row, WebOpen site)
    {
        row.Name.Text = site.Text;
        row.Folder.Text = Strings.Get(_chrome != null ? "OpenInChrome" : "OpenInBrowser");
        row.Kind.Text = Strings.Get("Website");
        AutomationProperties.SetName(row.Item, $"{row.Folder.Text}: {site.Text}");
        AutomationProperties.SetHelpText(row.Item, _chrome ?? "");
        string host = Websites.HostOf(site.Text);
        if (SiteIcon(host) is { } picture)
        {
            double size = Math.Clamp(Math.Round(picture.PixelWidth / Floating.Scale(this)), 16, IconSize);
            row.SiteIcon ??= new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            row.SiteIcon.Source = picture;
            row.SiteIcon.Width = row.SiteIcon.Height = size;
            ShowIcon(row, row.SiteIcon);
        }
        else ShowIcon(row, ChromeIcon(row));
    }

    /// <summary>
    /// A site's icon from Chrome, or null while it is decoded (the first time: the row shows Chrome's icon and takes
    /// the site's once it is ready) or when Chrome has none.
    /// </summary>
    private BitmapImage? SiteIcon(string host)
    {
        if (_siteIcons.TryGetValue(host, out BitmapImage? known)) return known;
        if (Sites.IconOf(host) is not { } png) return null;
        if (_siteIcons.Count >= 50) _siteIcons.Clear();
        _siteIcons[host] = null;
        DecodeSiteIcon(host, png);
        return null;
    }

    private async void DecodeSiteIcon(string host, byte[] png)
    {
        try
        {
            Windows.Storage.Streams.InMemoryRandomAccessStream stream = new();
            using (Windows.Storage.Streams.DataWriter writer = new(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(png);
                await writer.StoreAsync();
            }
            BitmapImage picture = new();
            await picture.SetSourceAsync(stream);
            _siteIcons[host] = picture;
            // The row may still be waiting for it.
            for (int i = 0; i < _targets.Count; i++)
                if (_targets[i] is WebOpen site && Websites.HostOf(site.Text) == host) FillSite(_rows[i], site);
        }
        catch (Exception e)
        {
            ThisApp.Log($"search bar: a site's icon wasn't decoded ({e.GetType().Name})");
        }
    }

    /// <summary>Chrome's icon as the Launchpad shows it, else its program's, else a globe: on the web rows.</summary>
    private FrameworkElement ChromeIcon(Row row)
    {
        Item? app = _chrome != null ? _board.Get(ChromeApp) : null;
        double scale = Floating.Scale(this);
        bool plain = _board.Settings.Icons == "plain";
        string look = app != null ? $"{app.Icon?.File}|{_board.LookKey(app.Id)}|{_board.HasOwnPicture(app.Id)}|{plain}|{AppIcons.Key}|{scale}|{_gridIcon()}" : _chrome ?? "globe";
        if (row.WebIcon == null || row.WebLook != look)
        {
            row.WebKeys = Array.Empty<string>();
            if (app != null)
            {
                row.WebIcon = Plates.Make(_board, app, IconSize, plain, scale, Math.Max(IconSize, _gridIcon()));
                row.WebKeys = Plates.LastKeys;
            }
            else if (_chrome != null)
            {
                // Chrome isn't on the Launchpad: its program's own icon.
                Image image = new() { Width = IconSize, Height = IconSize, Stretch = Stretch.Uniform };
                LoadIcon(_chrome, Path.GetFileName(_chrome), false, image);
                row.WebIcon = image;
            }
            else row.WebIcon = new TextBlock { Style = Res<Style>("PaCaption"), Text = "\uE774", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            row.WebLook = look;
        }
        return row.WebIcon!;
    }

    private sealed record WebSearch(string Text);

    /// <param name="Url">The address to open, with https:// or http://.</param>
    /// <param name="Text">As shown: what was typed, without "https://" or "www.".</param>
    private sealed record WebOpen(string Url, string Text);

    private void FillSettings(Row row, SettingsPages.Page page)
    {
        row.Name.Text = page.Name;
        row.Folder.Text = page.In;
        row.Kind.Text = Strings.Get("Settings");
        AutomationProperties.SetName(row.Item, page.Name);
        // The Settings app's own icon, as the Launchpad shows it; a gear if it isn't on the Launchpad.
        Item? app = _board.Get(SettingsApp);
        double scale = Floating.Scale(this);
        bool plain = _board.Settings.Icons == "plain";
        string look = app == null ? "gear" : $"{app.Icon?.File}|{_board.LookKey(app.Id)}|{_board.HasOwnPicture(app.Id)}|{plain}|{AppIcons.Key}|{scale}|{_gridIcon()}";
        if (row.SettingsIcon == null || row.SettingsLook != look)
        {
            row.SettingsKeys = Array.Empty<string>();
            row.SettingsIcon = app != null
                ? Plates.Make(_board, app, IconSize, plain, scale, Math.Max(IconSize, _gridIcon()))
                : new TextBlock { Style = Res<Style>("PaCaption"), Text = "\uE713", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (app != null) row.SettingsKeys = Plates.LastKeys;
            row.SettingsLook = look;
        }
        ShowIcon(row, row.SettingsIcon);
    }

    private void FillPc(Row row, Ranked r)
    {
        Hit hit = r.Hit;
        row.Name.Text = hit.Name;
        row.Folder.Text = PadWindow.ShortFolder(hit.Folder);
        row.Kind.Text = PadWindow.KindOf(hit.Name, hit.IsFolder);
        AutomationProperties.SetName(row.Item, hit.Name);
        LoadIcon(hit.FullPath, hit.Name, hit.IsFolder, row.FileIcon);
        ShowIcon(row, row.FileIcon);
    }

    private static void ShowIcon(Row row, FrameworkElement icon)
    {
        if (row.Icon.Children.Count == 1 && ReferenceEquals(row.Icon.Children[0], icon)) return;
        // An icon is in one row at a time: taken from where it was.
        if (icon.Parent is Panel old) old.Children.Remove(icon);
        row.Icon.Children.Clear();
        row.Icon.Children.Add(icon);
    }

    /// <summary>
    /// A file's icon, from a cache of at most 200: one per kind of file from Windows' icons by type, and
    /// one per file for programs, shortcuts and icons, which have their own (as in the Launchpad's search).
    /// </summary>
    private void LoadIcon(string fullPath, string name, bool isFolder, Image image)
    {
        string ext = Path.GetExtension(name).ToLowerInvariant();
        bool own = !isFolder && ext is ".exe" or ".lnk" or ".ico" or ".url";
        string key = isFolder ? "<folder>" : own ? fullPath : ext;
        image.Tag = key;
        if (_fileIcons.TryGetValue(key, out ImageSource? known))
        {
            image.Source = known;
            return;
        }
        image.Source = null;
        int pixels = (int)Math.Round(IconSize * Floating.Scale(this));
        string path = fullPath;
        bool folder = isFolder;
        ShellThread.PostIcon(() =>
        {
            Icons.Bgra? picture = own ? Icons.Small(path, pixels) ?? Icons.ForType(ext, false) : Icons.ForType(ext, folder);
            if (picture == null) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                WriteableBitmap bitmap = new(picture.Width, picture.Height);
                using (Stream s = bitmap.PixelBuffer.AsStream()) s.Write(picture.Pixels);
                bitmap.Invalidate();
                if (_fileIcons.Count >= 200) _fileIcons.Clear();
                _fileIcons[key] = bitmap;
                foreach (Row row in _rows)
                    if (row.FileIcon.Tag as string == key) row.FileIcon.Source = bitmap;
            });
        });
    }

    /// <summary>The chosen row: its stronger highlight and the accent bar; another row under the pointer: hover's highlight. Instant, no motion.</summary>
    private void Mark()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            Row r = _rows[i];
            bool chosen = i == _selected && i < _targets.Count;
            r.Chosen.Opacity = chosen ? 1 : 0;
            r.Highlight.Opacity = !chosen && r.Hovered && i < _targets.Count ? 1 : 0;
            r.Bar.Opacity = chosen ? 1 : 0;
        }
    }

    private void Choose(int index)
    {
        if (index < 0 || index >= _targets.Count) return;
        _selected = index;
        Mark();
        Reveal(index);
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Down or VirtualKey.Up:
                e.Handled = true;
                if (_targets.Count == 0) return;
                _moved = true;
                Choose(Math.Clamp(_selected + (e.Key == VirtualKey.Down ? 1 : -1), 0, _targets.Count - 1));
                break;
            // A page of results at a time.
            case VirtualKey.PageDown or VirtualKey.PageUp:
                e.Handled = true;
                if (_targets.Count == 0) return;
                _moved = true;
                Choose(Math.Clamp(_selected + (e.Key == VirtualKey.PageDown ? BarRows.InView : -BarRows.InView), 0, _targets.Count - 1));
                break;
            case VirtualKey.Enter:
                e.Handled = true;
                // Shift+Enter searches the web whichever row is chosen (Gu, 5 Dec 2026); Ctrl+Enter opens the chosen row's location.
                if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down)) SearchWeb();
                else Pick(InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down));
                break;
            case VirtualKey.Escape:
                e.Handled = true;
                if (_query.Text.Length > 0) _query.Text = "";
                else Close(returnFocus: true);
                break;
            // The field keeps the keyboard. Tab fills in the site shown in grey (Gu, 8 Dec 2026): what is typed becomes
            // its address, whose row is then chosen, so Enter opens it.
            case VirtualKey.Tab:
                e.Handled = true;
                if (_guess != null && _rest.Visibility == Visibility.Visible)
                {
                    string filled = _query.Text + _rest.Text;
                    _query.Text = filled;
                    _query.SelectionStart = filled.Length;
                    Steps.Note("search bar fills in a website");
                }
                break;
        }
    }

    /// <summary>Searches the web for what is typed, in Chrome, then closes. At once: the text is known before the rows show it.</summary>
    private void SearchWeb()
    {
        if (!IsOpen || _web == null) return;
        Steps.Note("search bar searches the web");
        Apps.SearchWeb(_web, _chrome);
        Close(returnFocus: false);
    }

    /// <summary>Opens the chosen row (its location with Ctrl), then closes.</summary>
    private void Pick(bool ctrl)
    {
        if (!IsOpen) return;
        // The rows don't show the last letter yet: what they will show opens.
        if (_textChanged)
        {
            _pickPending = true;
            _pickCtrl = ctrl;
            return;
        }
        int at = _selected;
        if (at < 0 || at >= _targets.Count) return;
        string typed = _query.Text;
        if (_targets[at] is WebOpen site)
        {
            // An address has no location to show.
            if (ctrl) return;
            Steps.Note("search bar opens a website");
            Apps.OpenWeb(site.Url, _chrome);
        }
        else if (_targets[at] is WebSearch)
        {
            // A search has no location to show.
            if (ctrl) return;
            // The one row only because This PC hasn't answered yet: what it brings may be what was meant.
            if (BarRows.EnterWaits(true, _moved, _pc.Running))
            {
                _pickPending = true;
                _pickCtrl = false;
                return;
            }
            SearchWeb();
            return;
        }
        else if (_targets[at] is Item item)
        {
            if (ctrl)
            {
                // A Store app has no file to show.
                if (item.Path == null) return;
                Apps.ShowInFolder(item.Path);
            }
            else
            {
                Steps.Note("search bar opens an item");
                Apps.Launch(item.Id, item.Path, admin: false);
                Usage.Opened(item.Id, typed);
                if (item.Path != null && item.Kind != ItemKind.App) Everything.CountRun(item.Path);
                // An app opened for the first time since it was installed loses its dot.
                if (_board.Opened(item.Id))
                {
                    _board.Save();
                    _board.RaiseChanged();
                }
            }
        }
        else if (_targets[at] is SettingsPages.Page page)
        {
            // A page has no location to show.
            if (ctrl) return;
            Steps.Note("search bar opens a Settings page");
            Apps.Launch("url:" + page.Address, null, admin: false);
            Usage.Opened(page.Key, typed);
        }
        else
        {
            // A row of the text before: what comes in its place opens.
            if (_pcStale)
            {
                _pickPending = true;
                _pickCtrl = ctrl;
                return;
            }
            string path = ((Ranked)_targets[at]).Hit.FullPath;
            if (ctrl) Apps.ShowInFolder(path);
            else
            {
                Steps.Note("search bar opens a file");
                Apps.Launch("path:" + path, null, admin: false);
                Usage.Opened(path, typed);
                Everything.CountRun(path);
            }
        }
        Close(returnFocus: false);
    }

    /// <summary>
    /// A full-screen program is in front (a game, a video, a presentation), where the bar isn't
    /// wanted; the Launchpad itself is checked for before this.
    /// </summary>
    public static bool FullScreenInFront() => SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);

    // Fills X and Y with 0 and Width and Height with the far corner, which for this call is the size.
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out RectInt32 rect);
}
