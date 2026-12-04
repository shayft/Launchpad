using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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
/// items first, then This PC, matched and ranked as in the Launchpad's own search. It is the design
/// system's Launcher: 600 wide, a 52 field, up to six 44 rows with the kind of thing at the right and
/// Enter on the chosen one, frosted glass. Up and Down move, Enter opens, Ctrl+Enter opens the
/// location, Esc clears and then closes; so do Left Alt twice again, a click elsewhere and opening
/// something. The keyboard goes back to the window that had it.
///
/// Made once and kept: closed, it is cloaked like the Launchpad (not drawn, no clicks), so it opens at
/// once. Rows are made once too and filled in again for each keystroke, as WinUI keeps what it drew
/// for every element it was given.
/// </summary>
internal sealed class SearchBar : Window
{
    private const double BarWidth = 600, FieldHeight = 52, RowHeight = 44, IconSize = 28;
    private const int MaxRows = 6;
    /// <summary>Windows' Settings app: its icon on the rows of Settings pages.</summary>
    private const string SettingsApp = "app:windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";

    private readonly Board _board;
    private readonly Func<double> _gridIcon;
    private readonly Grid _root = new();
    private readonly StackPanel _body = new();
    private readonly TextBox _query = new();
    private readonly Border _divider = new();
    private readonly ListView _list = new();
    private readonly List<Row> _rows = new();
    private readonly PcQuery _pc;
    private List<Item> _local = new();
    private List<SettingsPages.Page> _settings = new();
    private List<Ranked> _pcFound = new();
    /// <summary>The This PC rows are of the text before: the new ones are on their way.</summary>
    private bool _pcStale;
    /// <summary>Enter on a This PC row of the text before: it opens what comes in its place.</summary>
    private bool _pickPending, _pickCtrl;
    private readonly List<object> _targets = new();
    private nint _previous;
    private long _openedAt;
    private readonly Dictionary<string, (string Look, FrameworkElement Icon)> _itemIcons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageSource> _fileIcons = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Row
    {
        public required ListViewItem Item;
        public required Grid Icon;
        public required Image FileIcon;
        public required TextBlock Name, Folder, Kind;
        public required Border EnterKey;
        /// <summary>The Settings app's icon for this row, made when first needed: an icon is in one row at a time.</summary>
        public FrameworkElement? SettingsIcon;
        public string? SettingsLook;
    }

    /// <param name="gridIcon">The grid's icon size: icons are decoded as that, sharing the grid's pictures.</param>
    public SearchBar(Board board, Func<double> gridIcon)
    {
        _board = board;
        _gridIcon = gridIcon;
        Title = "Launchpad search";
        Content = _root;
        Build();
        Floating.Setup(this, _root, glass: true, closeOnClickAway: false);
        _pc = new PcQuery(DispatcherQueue, () => _board.Settings, Above, "Search bar, This PC");
        _pc.Answered += OnPcAnswered;
        Activated += (_, e) =>
        {
            // Clicked away. Not in its first moments: a window that couldn't come forward hears this at once.
            if (e.WindowActivationState == WindowActivationState.Deactivated && IsOpen && Environment.TickCount64 - _openedAt > 150)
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
        Grid.SetColumn(_query, 1);
        field.Children.Add(_query);
        _body.Children.Add(field);

        _divider.Style = Res<Style>("PaDivider");
        _divider.Visibility = Visibility.Collapsed;
        _body.Children.Add(_divider);

        // Windows' own list: its selection is the design's (a neutral highlight and an accent bar).
        _list.Padding = new Thickness(0, 2, 0, 2);
        _list.IsTabStop = false;
        _list.SelectionMode = ListViewSelectionMode.Single;
        _list.IsItemClickEnabled = true;
        _list.Visibility = Visibility.Collapsed;
        _list.Resources["ListViewItemMinHeight"] = RowHeight;
        _list.ItemClick += (_, e) =>
        {
            int at = _rows.FindIndex(r => ReferenceEquals(r.Item, e.ClickedItem) || ReferenceEquals(r.Item.Content, e.ClickedItem));
            if (at < 0) return;
            _list.SelectedIndex = at;
            Pick(ctrl: false);
        };
        _list.SelectionChanged += (_, _) => MarkSelected();
        _body.Children.Add(_list);
        for (int i = 0; i < MaxRows; i++) _rows.Add(NewRow());

        _root.Children.Add(_body);
        _root.PreviewKeyDown += OnKey;
    }

    private Row NewRow()
    {
        Grid row = new() { ColumnSpacing = 12, Height = RowHeight };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconSize) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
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
        // The Enter key shows on the chosen row only, so it's clear what Enter will open.
        Border key = new() { Style = Res<Style>("PaKey"), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        key.Child = new TextBlock { Text = "Enter", Style = Res<Style>("PaKeyText") };
        Grid.SetColumn(key, 3);
        row.Children.Add(key);
        ListViewItem item = new() { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        return new Row { Item = item, Icon = icon, FileIcon = fileIcon, Name = title, Folder = folder, Kind = kind, EnterKey = key };
    }

    /// <summary>Shown once while cloaked, so WinUI has it all ready for the first open.</summary>
    public void Prepare()
    {
        if (AppWindow.IsVisible) return;
        Look.ApplyTo(_root);
        Floating.Resize(this, BarWidth, FieldHeight);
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
        _query.PlaceholderText = Strings.Get("Search");
        // Moved to the screen under the pointer first, so it is sized at that screen's scale.
        PointInt32 pointer = Floating.Pointer();
        AppWindow.Move(pointer);
        Floating.Resize(this, BarWidth, HeightFor(_targets.Count));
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
        if (!ComeForward())
        {
            // Shown without the keyboard it couldn't be typed into, nor closed by a click elsewhere.
            ThisApp.Log("search bar: Windows didn't let it come forward, so it closed again");
            Close(returnFocus: false);
            return;
        }
        _query.Focus(FocusState.Programmatic);
        Motion.Arrive(new UIElement[] { _body });
    }

    /// <param name="returnFocus">False when what was opened comes forward itself, or something else was clicked.</param>
    public void Close(bool returnFocus)
    {
        if (!IsOpen || Quitting) return;
        IsOpen = false;
        Steps.Note("search bar closes");
        _pc.Stop();
        _pickPending = false;
        Cloak(true);
        if (returnFocus) GiveBack();
        else
        {
            // Something was opened but never came forward (or nothing was clicked instead): the keyboard goes back after 2 s, as from the Launchpad.
            Microsoft.UI.Dispatching.DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.IsRepeating = false;
            timer.OnTick(t =>
            {
                t.Stop();
                if (!IsOpen) GiveBack();
            });
            timer.Start();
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

    /// <summary>
    /// A program in the background may not bring its window forward after a key it only watched
    /// (Left Alt twice, unlike a shortcut Windows hands it): Windows allows it just after the program's
    /// own input, so a mouse move of nothing goes first (the design system's starter, 3 Dec 2026).
    /// </summary>
    /// <returns>False when it still isn't in front.</returns>
    private bool ComeForward()
    {
        nint me = Handle;
        if (GetForegroundWindow() == me) return true;
        Input[] move = { new() { Type = 0, Mouse = new MouseInput { Flags = 0x0001 } } };
        SendInput(1, move, Marshal.SizeOf<Input>());
        Native.SetForegroundWindow(me);
        return GetForegroundWindow() == me;
    }

    private void Cloak(bool on)
    {
        int value = on ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 13, ref value, sizeof(int));
    }

    /// <summary>The field, then a divider, 2 above and below the list and 44 a row (worked out, as a list that hasn't been shown measures its rows too short).</summary>
    private static double HeightFor(int rows) => rows == 0 ? FieldHeight : FieldHeight + 1 + 4 + rows * RowHeight;

    private IReadOnlySet<string> Above() => new HashSet<string>(_local.Where(i => i.Path != null).Select(i => i.Path!), StringComparer.OrdinalIgnoreCase);

    private void Search()
    {
        string text = _query.Text.Trim();
        if (text.Length == 0)
        {
            _local = new();
            _settings = new();
            _pcFound = new();
            _pcStale = false;
            _pc.Stop();
            Render(select: 0);
            return;
        }
        // Not the Launchpad's own folders (the bar opens things), nor apps no longer installed.
        _local = LocalSearch.Find(_board, text, MaxRows, folders: false).Where(i => !(i.Missing && i.Kind == ItemKind.App)).ToList();
        _settings = SettingsPages.Find(text, 3);
        _pcStale = _pcFound.Count > 0;
        // Answers at once (with nothing) when This PC isn't asked: too short, or off.
        _pc.Ask(text);
        Render(select: 0);
    }

    private void OnPcAnswered(string? state, List<Ranked>? found)
    {
        // "Loading": the rows of the text before stay for now.
        if (state == "Loading") return;
        _pcFound = found ?? new();
        _pcStale = false;
        Render(select: null);
        if (_pickPending)
        {
            _pickPending = false;
            Pick(_pickCtrl);
        }
    }

    /// <param name="select">The row to choose, or null to keep the choice.</param>
    private void Render(int? select)
    {
        int l = _local.Count, s = _settings.Count, p = _pcFound.Count;
        // The Launchpad's items first, then Settings pages, then This PC. Settings and This PC keep two
        // rows each when they have rows (This PC also while its first answer is on its way, so rows are
        // only added when it comes); the Launchpad's items take the rest.
        bool coming = _pc.Running && p == 0;
        int pcRoom = coming ? 2 : Math.Min(p, 2);
        int localShown = Math.Min(l, MaxRows - Math.Min(s, 2) - pcRoom);
        int settingsShown = Math.Min(s, MaxRows - localShown - pcRoom);
        int pcShown = Math.Min(p, MaxRows - localShown - settingsShown);
        int keep = _list.SelectedIndex;
        _targets.Clear();
        for (int i = 0; i < localShown; i++) _targets.Add(_local[i]);
        for (int i = 0; i < settingsShown; i++) _targets.Add(_settings[i]);
        for (int i = 0; i < pcShown; i++) _targets.Add(_pcFound[i]);
        for (int i = 0; i < _targets.Count; i++)
        {
            if (_targets[i] is Item item) FillLocal(_rows[i], item);
            else if (_targets[i] is SettingsPages.Page page) FillSettings(_rows[i], page);
            else FillPc(_rows[i], (Ranked)_targets[i]);
        }
        // The list holds exactly the rows in use, in order; the same rows each time.
        while (_list.Items.Count > _targets.Count) _list.Items.RemoveAt(_list.Items.Count - 1);
        for (int i = 0; i < _targets.Count; i++)
        {
            if (i < _list.Items.Count && ReferenceEquals(_list.Items[i], _rows[i].Item)) continue;
            if (i < _list.Items.Count) _list.Items[i] = _rows[i].Item;
            else _list.Items.Add(_rows[i].Item);
        }
        bool any = _targets.Count > 0;
        _divider.Visibility = _list.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (any) _list.SelectedIndex = Math.Clamp(select ?? Math.Max(0, keep), 0, _targets.Count - 1);
        MarkSelected();
        if (IsOpen) Floating.Resize(this, BarWidth, HeightFor(_targets.Count));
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
            known = (look, Plates.Make(_board, item, IconSize, plain, scale, Math.Max(IconSize, _gridIcon())));
            _itemIcons[item.Id] = known;
        }
        ShowIcon(row, known.Icon);
    }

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
            row.SettingsIcon = app != null
                ? Plates.Make(_board, app, IconSize, plain, scale, Math.Max(IconSize, _gridIcon()))
                : new TextBlock { Style = Res<Style>("PaCaption"), Text = "\uE713", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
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
        LoadFileIcon(hit, row.FileIcon);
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
    private void LoadFileIcon(Hit hit, Image image)
    {
        string ext = Path.GetExtension(hit.Name).ToLowerInvariant();
        bool own = !hit.IsFolder && ext is ".exe" or ".lnk" or ".ico" or ".url";
        string key = hit.IsFolder ? "<folder>" : own ? hit.FullPath : ext;
        image.Tag = key;
        if (_fileIcons.TryGetValue(key, out ImageSource? known))
        {
            image.Source = known;
            return;
        }
        image.Source = null;
        int pixels = (int)Math.Round(IconSize * Floating.Scale(this));
        string path = hit.FullPath;
        bool folder = hit.IsFolder;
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

    private void MarkSelected()
    {
        for (int i = 0; i < _rows.Count; i++)
            _rows[i].EnterKey.Visibility = i == _list.SelectedIndex && i < _targets.Count ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Down or VirtualKey.Up:
                e.Handled = true;
                if (_targets.Count == 0) return;
                _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (e.Key == VirtualKey.Down ? 1 : -1), 0, _targets.Count - 1);
                break;
            case VirtualKey.Enter:
                e.Handled = true;
                Pick(InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down));
                break;
            case VirtualKey.Escape:
                e.Handled = true;
                if (_query.Text.Length > 0) _query.Text = "";
                else Close(returnFocus: true);
                break;
            // The field keeps the keyboard.
            case VirtualKey.Tab:
                e.Handled = true;
                break;
        }
    }

    /// <summary>Opens the chosen row (its location with Ctrl), then closes.</summary>
    private void Pick(bool ctrl)
    {
        int at = _list.SelectedIndex;
        if (!IsOpen || at < 0 || at >= _targets.Count) return;
        string typed = _query.Text;
        if (_targets[at] is Item item)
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

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx, Dy;
        public uint Data, Flags, Time;
        public nint Extra;
    }

    /// <summary>INPUT with the mouse member, its largest.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public MouseInput Mouse;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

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
}
