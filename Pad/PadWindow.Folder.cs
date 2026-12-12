using Launchpad.Model;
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
/// An open folder, as macOS shows one (measured, 1 Dec 2026): a wide panel of glass in the middle, its
/// items in the grid's own columns, up to five rows per folder page, its name above it; the page, the
/// dots and the search field fade away. Dragging an item out of the panel takes it out of the folder.
/// The hidden apps open in the same panel (Hidden in the empty-space menu): a click on one, or
/// dragging it out, shows it again.
/// </summary>
internal sealed partial class PadWindow
{
    /// <summary>Rows on one of a folder's pages at most.</summary>
    private int FolderMaxRows => Math.Min(5, _m.Rows);

    /// <summary>Items on one of a folder's pages.</summary>
    private int FolderPerPage => Math.Max(1, _m.Cols * FolderMaxRows);

    /// <summary>The panel's share of the window's width, its room above and below the rows together, and its corners.</summary>
    private const double FolderShare = 0.903, FolderRoom = 66, FolderCorner = 43;

    /// <summary>What _openFolder holds while the panel shows the hidden apps.</summary>
    private const string HiddenPanel = "hidden:";

    private bool HiddenOpen => _openFolder == HiddenPanel;

    /// <summary>
    /// What a panel holds: a folder's items, or the hidden apps (the layout's own list, so moving
    /// one inside the panel reorders it). Null when there is no such folder or nothing is hidden.
    /// </summary>
    private FolderData? PanelData(string? id)
    {
        // A folder from the PC: its name, and no items of Launchpad's (its rows are its own, see PcView).
        if (_pc != null && string.Equals(id, _pc.Id, StringComparison.OrdinalIgnoreCase)) return _pc.Data;
        if (id != HiddenPanel) return id != null ? _board.Folder(id) : null;
        if (_board.HiddenCount == 0) return null;
        return new FolderData { Name = PersonalApps.Strings.Get("Hidden"), Items = _board.Layout.Hidden };
    }

    private readonly Grid _folderLayer = new() { Visibility = Visibility.Collapsed };
    private readonly Border _folderPanel = new() { CornerRadius = new CornerRadius(FolderCorner), Tag = "solid", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _folderName = new() { FontSize = 28, FontWeight = FontWeights.Light, Foreground = new SolidColorBrush(PadColors.Text), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Canvas _folderCanvas = new();
    private readonly StackPanel _folderDots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 0 };
    private readonly Dictionary<string, Tile> _folderTiles = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Tiles of folders shown earlier, kept off the panel for the next time, the newest
    /// <see cref="FolderSpareTiles"/>: making the tiles was most of the work before a folder opened
    /// (measured: 22 ms for a full folder, 8 ms with its tiles kept; 26 Nov 2026).
    /// </summary>
    private readonly Dictionary<string, (Tile Tile, long Stamp)> _spareFolderTiles = new(StringComparer.OrdinalIgnoreCase);
    private const int FolderSpareTiles = 36;
    private long _spareStamp;
    private string? _openFolder;
    /// <summary>The open folder's tile on the page, whose icon the panel grew out of.</summary>
    private Tile? _openedIcon;
    /// <summary>The folder whose panel is on its way out: opened again meanwhile, the panel turns round where it is.</summary>
    private string? _closingFolder;
    private int _folderPage;
    private double _folderCellW;
    /// <summary>Where the open folder's panel is laid out, in the window's coordinates.</summary>
    private Rect _folderPanelRect;
    /// <summary>The row above the panel holding the folder's name; its rename box goes in here, so it is where the name is.</summary>
    private readonly Grid _folderNameRow = new() { Height = 44, MinWidth = 160, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Colors.Transparent), Tag = "solid" };
    /// <summary>The row the folder's name stands in: 44 at Windows' usual text size, taller with larger text.</summary>
    private double FolderNameHeight => Math.Round(44 * Math.Max(1, _m.TextScale));
    private TextBox? _renameBox;
    /// <summary>The outline around the name being changed (see BeginRename).</summary>
    private Border? _renameFrame;
    private string? _renameId;
    /// <summary>The tile being renamed: its name is hidden meanwhile, as it showed through the box.</summary>
    private Tile? _renameTile;

    private int FolderColumns { get; set; } = 1;

    /// <summary>What a Launchpad folder's panel holds (its tiles and dots); a PC folder's list takes its place while one is open.</summary>
    private Grid? _folderInside;

    private Grid BuildFolderLayer()
    {
        // Grey glass: macOS's is white at half strength, on which white names read at about 3:1. On this
        // they read at 4.6:1 mostly and 3.5:1 at the brightest place behind (Gu wanted it lighter than
        // what 4.5:1 everywhere allows, 1 Dec 2026). A tint, not a blur: what is behind it is the blurred
        // wallpaper alone, as the page fades away.
        _folderPanel.Background = new SolidColorBrush(PadColors.Panel);
        _folderPanel.BorderBrush = new SolidColorBrush(PadColors.Line(0.12));
        _folderPanel.BorderThickness = new Thickness(1);
        Grid name = _folderNameRow;
        name.Children.Add(_folderName);
        name.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (_openFolder != null && !SecondOfDoubleClick(e)) BeginRenameFolder();
        };
        Grid inside = new();
        _folderCanvas.HorizontalAlignment = HorizontalAlignment.Center;
        _folderCanvas.VerticalAlignment = VerticalAlignment.Center;
        _folderDots.VerticalAlignment = VerticalAlignment.Bottom;
        _folderDots.Margin = new Thickness(0, 0, 0, 8);
        inside.Children.Add(_folderCanvas);
        inside.Children.Add(_folderDots);
        _folderPanel.Child = inside;
        _folderInside = inside;
        _folderPanel.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnFolderWheel), true);
        _folderLayer.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPcBackButton), true);
        _folderLayer.Children.Add(_folderPanel);
        _folderLayer.Children.Add(name);
        return _folderLayer;
    }

    private int FolderPages()
    {
        int count = _openFolder != null ? FolderSlots().Count : 0;
        return Math.Max(1, (count + FolderPerPage - 1) / FolderPerPage);
    }

    /// <summary>Wheel steps smaller than a notch over the open panel, added up, and whether they have turned its page already; the gesture ends after 90 ms without a step.</summary>
    private int _folderWheel;
    private bool _folderWheelTurned;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _folderWheelQuiet;

    /// <summary>
    /// The wheel over the open panel, by the grid's rule: a whole notch is one page, and smaller steps
    /// (a touchpad, a smooth wheel) turn one page per swipe. Every step used to turn a page, so one
    /// touchpad swipe went through several (a review's finding, 26 Nov 2026).
    /// </summary>
    private void OnFolderWheel(object sender, PointerRoutedEventArgs e)
    {
        InputSeen();
        e.Handled = true;
        Microsoft.UI.Input.PointerPointProperties props = e.GetCurrentPoint(_folderPanel).Properties;
        int delta = props.MouseWheelDelta;
        if (delta == 0) return;
        // Towards the next page: scrolling right, or scrolling down.
        int towardNext = props.IsHorizontalMouseWheel ? delta : -delta;
        bool going = _folderWheelQuiet?.IsRunning == true;
        if (!going && delta % 120 == 0)
        {
            TurnFolderPage(_folderPage + Math.Sign(towardNext));
            return;
        }
        if (_folderWheelQuiet == null)
        {
            _folderWheelQuiet = DispatcherQueue.CreateTimer();
            _folderWheelQuiet.Interval = TimeSpan.FromMilliseconds(90);
            _folderWheelQuiet.IsRepeating = false;
        }
        if (!going)
        {
            _folderWheel = 0;
            _folderWheelTurned = false;
        }
        _folderWheel += towardNext;
        if (!_folderWheelTurned && Math.Abs(_folderWheel) >= 60)
        {
            _folderWheelTurned = true;
            TurnFolderPage(_folderPage + Math.Sign(_folderWheel));
        }
        _folderWheelQuiet.Stop();
        _folderWheelQuiet.Start();
    }

    /// <summary>Shows another page of the open panel. Nothing stays chosen on the one left, where Enter would open it unseen.</summary>
    private void TurnFolderPage(int page)
    {
        page = Math.Clamp(page, 0, FolderPages() - 1);
        if (page == _folderPage) return;
        EndRename(save: true);
        SelectTile(null);
        _folderPage = page;
        LayoutFolder();
    }

    public void OpenFolder(string id, bool rename = false)
    {
        if (PanelData(id) == null) return;
        Steps.Note("folder");
        if (_openFolder != null) CloseFolder(animate: false);
        bool turned = string.Equals(_closingFolder, id, StringComparison.OrdinalIgnoreCase);
        _closingFolder = null;
        _openFolder = id;
        if (!turned) _folderPage = 0;
        SelectTile(null);
        _folderLayer.Visibility = Visibility.Visible;
        // The faded grid behind takes no clicks; a click there closes the folder.
        _pagesHost.IsHitTestVisible = false;
        _folderPanel.IsHitTestVisible = true;
        Rect before = _folderPanelRect;
        LayoutFolder();
        // Another size, as something was taken out of it: it comes afresh.
        turned &= before == _folderPanelRect;
        _folderPanel.UpdateLayout();
        int ms;
        // It grows out of its icon on the grid; opened any other way, it comes in where it is.
        if (FolderIconRect(id) is { } icon)
        {
            ms = Motion2.GrowFrom(_folderPanel, icon, _folderPanelRect, turned);
            // The icon becomes the panel.
            _openedIcon = _tiles[id];
            _openedIcon.ShowPlate(false, turned ? 80 : 0);
        }
        else ms = Motion2.Rise(_folderPanel, _folderPanelRect, turned);
        if (!Soaking) FrameLog.Watch("folder open", ms, Handle);
        ShowPageBehind(false, ms);
        if (!turned) Motion2.Fade(_folderNameRow, 0, 0);
        Motion2.Fade(_folderNameRow, 1, ms, slowing: true);
        if (rename) DispatcherQueue.Post(BeginRenameFolder);
    }

    /// <summary>The page, the dots and the search field: gone behind an open folder, as on macOS.</summary>
    private void ShowPageBehind(bool on, int ms)
    {
        _dots.IsHitTestVisible = on && !_resultsShown;
        _searchBox.IsHitTestVisible = on;
        Motion2.Fade(_pagesHost, on ? 1 : 0, ms, slowing: true);
        Motion2.Fade(_dots, on ? 1 : 0, ms, slowing: true);
        Motion2.Fade(_searchBox, on ? 1 : 0, ms, slowing: true);
    }

    /// <summary>Where a folder's icon is on the page in view, in the window's coordinates, or null when it isn't showing there.</summary>
    private Rect? FolderIconRect(string id)
    {
        if (_resultsShown || !_tiles.TryGetValue(id, out Tile? tile) || tile.Visibility != Visibility.Visible || tile.Opacity == 0) return null;
        if (_board.Find(id).Page != _page) return null;
        // The page in view sits where it is laid out, so the layout position is where it shows. Not asked
        // of WinUI in the window's coordinates: it counts where the compositor has the page at that
        // moment, which is still the page before when this one was just put in view.
        FrameworkElement plate = tile.PlateHost;
        Rect r = plate.TransformToVisual(tile).TransformBounds(new Rect(0, 0, plate.ActualWidth, plate.ActualHeight));
        return r.Width > 0 && r.Height > 0 ? new Rect(Canvas.GetLeft(tile) + r.X, Canvas.GetTop(tile) + r.Y, r.Width, r.Height) : null;
    }

    /// <summary>Esc or a click outside closes the folder first, then the Launchpad.</summary>
    public void CloseFolder(bool animate = true)
    {
        if (_openFolder == null) return;
        ClosePcProperties();
        PcClosed();
        Steps.Note(animate ? "folder closes" : "folder closes at once");
        EndRename(save: true);
        string closing = _openFolder;
        _openFolder = null;
        _closingFolder = animate ? closing : null;
        _pagesHost.IsHitTestVisible = !_resultsShown;
        // What is under the panel can be clicked while it goes: its own icon, to have it back.
        _folderPanel.IsHitTestVisible = false;
        int ms = 0;
        // Back into its icon, if it is still on the page in view.
        if (animate)
            ms = FolderIconRect(closing) is { } icon ? Motion2.ShrinkInto(_folderPanel, _folderPanelRect, icon, Gone) : Motion2.Sink(_folderPanel, _folderPanelRect, Gone);
        ShowPageBehind(true, ms);
        Motion2.Fade(_folderNameRow, 0, animate ? 120 : 0);
        // A selection inside the folder goes with it: kept, Enter opened that item from the closed
        // folder (a review's finding, 26 Nov 2026).
        if (_selected != null && _folderTiles.ContainsKey(_selected)) _selected = null;
        foreach (Tile tile in _folderTiles.Values) tile.Selected = false;
        // As the panel fades into it, in the last half of its way.
        _openedIcon?.ShowPlate(true, ms / 2, ms / 2);
        _openedIcon = null;
        if (!animate) Gone();
        else if (!Soaking) FrameLog.Watch("folder close", ms, Handle);

        void Gone()
        {
            if (_openFolder != null) return;
            _closingFolder = null;
            _folderLayer.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>The folder's items in order, with a gap where a dragged item would go.</summary>
    private List<string?> FolderSlots()
    {
        // Hidden apps Windows no longer has have no item to show.
        List<string> items = (PanelData(_openFolder)?.Items ?? new()).Where(id => _board.Get(id) != null).ToList();
        if (_drag is not { InFolder: true } d) return items.Cast<string?>().ToList();
        List<string?> slots = items.Where(x => !string.Equals(x, d.Id, StringComparison.OrdinalIgnoreCase)).Cast<string?>().ToList();
        slots.Insert(Math.Clamp(d.FolderInsert, 0, slots.Count), null);
        return slots;
    }

    private void LayoutFolder(bool animate = false)
    {
        if (PanelData(_openFolder) is not { } folder)
        {
            // The open folder is gone (its items left it, an app in it was uninstalled): it closes.
            if (_openFolder != null) CloseFolder();
            return;
        }
        if (_pc != null)
        {
            LayoutPc();
            return;
        }
        LayoutLaunchpadFolder();
        _folderName.Text = folder.Name;
        List<string?> slots = FolderSlots();
        int perPage = FolderPerPage;
        int pages = Math.Max(1, (slots.Count + perPage - 1) / perPage);
        _folderPage = Math.Clamp(_folderPage, 0, pages - 1);
        int shownCount = Math.Max(1, Math.Min(slots.Count, perPage));
        // The grid's own columns, filled from the left, however few there are, as on macOS.
        int cols = _m.Cols;
        int rows = Math.Max(1, Math.Min(FolderMaxRows, (shownCount + cols - 1) / cols));
        FolderColumns = cols;
        _folderCellW = _m.CellW;
        double width = cols * _folderCellW, left = 0;
        _folderCanvas.Width = width;
        _folderCanvas.Height = rows * _m.CellH;

        HashSet<string> shown = new(StringComparer.OrdinalIgnoreCase);
        for (int s = _folderPage * perPage; s < Math.Min(slots.Count, (_folderPage + 1) * perPage); s++)
        {
            if (slots[s] is not { } id || _board.Get(id) is not { } item) continue;
            shown.Add(id);
            // Just put on the panel: it slides from nowhere, even if it was on another folder's panel before.
            bool fresh = false;
            if (!_folderTiles.TryGetValue(id, out Tile? tile))
            {
                fresh = true;
                if (_spareFolderTiles.Remove(id, out (Tile Tile, long Stamp) spare)) tile = spare.Tile;
                else
                {
                    tile = new Tile(id);
                    tile.Block.Tag = "solid";
                    Tile t = tile;
                    tile.Block.PointerPressed += (_, e) => OnTilePressed(t, e);
                    tile.Block.RightTapped += (_, e) =>
                    {
                        e.Handled = true;
                        ShowItemMenu(t, e.GetPosition(t.Block));
                    };
                }
                _folderTiles[id] = tile;
                _folderCanvas.Children.Add(tile);
            }
            string look = $"{_m.Icon}|{_m.Text}|{_folderCellW}|{_m.CellH}|{_board.Settings.Icons}|{AppIcons.Key}|{item.Name}|{item.Icon?.File}|{_board.LookKey(item.Id)}|{_board.IsNew(item.Id)}";
            if (tile.Tag as string != look)
            {
                tile.Build(_board, item, _folderCellW, _m.CellH, _m.Icon, Math.Min(_m.LabelW, _folderCellW - 8), Plain, _m.Scale, text: _m.Text);
                tile.Tag = look;
            }
            int local = s - _folderPage * perPage;
            double x = left + local % cols * _folderCellW, y = local / cols * _m.CellH;
            if (animate && !fresh && tile.Visibility == Visibility.Visible)
            {
                double ox = Canvas.GetLeft(tile), oy = Canvas.GetTop(tile);
                if (ox != x || oy != y) Motion2.SlideFrom(tile, new Vector2((float)(ox - x), (float)(oy - y)), further: true);
            }
            Canvas.SetLeft(tile, x);
            Canvas.SetTop(tile, y);
            tile.Visibility = Visibility.Visible;
        }
        foreach (string id in _folderTiles.Keys.Where(k => !shown.Contains(k)).ToList())
        {
            Tile gone = _folderTiles[id];
            _folderCanvas.Children.Remove(gone);
            _folderTiles.Remove(id);
            KeepSpare(gone);
        }

        _folderDots.Children.Clear();
        if (pages > 1)
        {
            for (int i = 0; i < pages; i++)
            {
                int page = i;
                Grid dot = new() { Width = 20, Height = 20, Background = new SolidColorBrush(Colors.Transparent), Tag = "solid" };
                dot.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(PadColors.Text), Opacity = i == _folderPage ? 1 : 0.4 });
                dot.PointerPressed += (_, e) =>
                {
                    e.Handled = true;
                    if (!SecondOfDoubleClick(e)) TurnFolderPage(page);
                };
                _folderDots.Children.Add(dot);
            }
        }
        // In the middle of the window, its name above it.
        double panelWidth = Math.Max(_m.W * FolderShare, width + 24);
        double panelHeight = _folderCanvas.Height + FolderRoom;
        double top = Math.Max(FolderNameHeight + 12, (_m.H - panelHeight) / 2);
        _folderPanel.Margin = new Thickness((_m.W - panelWidth) / 2, top, 0, 0);
        _folderPanel.Width = panelWidth;
        _folderPanel.Height = panelHeight;
        _folderPanelRect = new Rect((_m.W - panelWidth) / 2, top, panelWidth, panelHeight);
        _folderNameRow.Height = FolderNameHeight;
        _folderNameRow.Margin = new Thickness(0, top - FolderNameHeight - 10, 0, 0);
    }

    /// <summary>A tile off the panel is kept for the next time, unless its item has gone; the oldest spare goes once there are too many.</summary>
    private void KeepSpare(Tile tile)
    {
        if (_board.Get(tile.Id) == null) return;
        tile.Selected = false;
        tile.ResetHover();
        _spareFolderTiles[tile.Id] = (tile, ++_spareStamp);
        if (_spareFolderTiles.Count <= FolderSpareTiles) return;
        string oldest = _spareFolderTiles.MinBy(kv => kv.Value.Stamp).Key;
        _spareFolderTiles.Remove(oldest);
    }

    private void FolderDragTo(DragState d, Point p)
    {
        // Where it is laid out: it may still be growing out of its icon.
        Rect panel = _folderPanelRect;
        bool outside = p.X < panel.Left - 24 || p.X > panel.Right + 24 || p.Y < panel.Top - 24 || p.Y > panel.Bottom + 24;
        // Just opened under the drag: the folder's icon, and the pointer, can be far from the panel.
        if (outside && d.Sprung) return;
        d.Sprung = false;
        if (outside)
        {
            StayPut(d);
            // Out of the panel: out of the folder, and on with an ordinary drag over the page.
            d.InFolder = false;
            // A folder that held only this one goes, and the items after it move forward.
            _board.Lift(d.Id);
            CloseFolder();
            d.Page = Math.Min(_page, Math.Max(0, _board.Layout.Pages.Count - 1));
            LeaveSource(d, away: d.Page != d.Source);
            d.Insert = d.Page < _board.Layout.Pages.Count ? _board.Layout.Pages[d.Page].Count : 0;
            PlaceTiles(animate: true);
            DragTo(p);
            return;
        }
        Point local = new(p.X - panel.X - (panel.Width - _folderCanvas.Width) / 2, p.Y - panel.Y - (panel.Height - _folderCanvas.Height) / 2);
        int col = Math.Clamp((int)Math.Floor(local.X / _folderCellW), 0, FolderColumns - 1);
        int row = Math.Clamp((int)Math.Floor(local.Y / _m.CellH), 0, FolderMaxRows - 1);
        List<string> items = (PanelData(_openFolder)?.Items ?? new()).Where(x => !string.Equals(x, d.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        int slot = _folderPage * FolderPerPage + row * FolderColumns + col;
        SetInsert(d, Math.Clamp(slot, 0, items.Count));
    }

    private void FolderDrop(DragState d, Point ghostAt)
    {
        if (PanelData(_openFolder) is not { } folder) return;
        // Into a folder: it has left the page it came from.
        LeaveSource(d, away: true);
        folder.Items.RemoveAll(x => string.Equals(x, d.Id, StringComparison.OrdinalIgnoreCase));
        folder.Items.Insert(Math.Clamp(d.FolderInsert, 0, folder.Items.Count), d.Id);
        // It may have been its page's only item.
        _board.Normalize();
        _board.Save();
        LayoutFolder(animate: true);
        PlaceTiles(animate: false);
        if (_folderTiles.TryGetValue(d.Id, out Tile? tile))
        {
            Point at = tile.TransformToVisual(_root).TransformPoint(new Point(0, 0));
            Motion2.SlideFrom(tile, new Vector2((float)(ghostAt.X - at.X), (float)(ghostAt.Y - at.Y)));
        }
    }

    private void BeginRenameFolder()
    {
        // The hidden apps' panel has no name to change: it isn't a folder.
        if (_openFolder == null || _board.Folder(_openFolder) is not { } folder) return;
        // In the name's own row, so it sits where the name is from the first frame.
        _folderName.UpdateLayout();
        BeginRename(_openFolder, folder.Name, _folderName, Math.Max(360, _folderName.ActualWidth + 48), _folderNameRow);
    }

    /// <summary>
    /// Rename, where the name is (Gu, 8 Dec 2026): the name is edited in place, in its own font, size and
    /// place, so nothing moves, with only an outline around it to say it is being changed. Until then it was
    /// a dark box of its own, a little lower, in a smaller font for a folder, with Windows' clear button, and
    /// the selected letters didn't show. Centred in <paramref name="host"/>, it moves along with a page or a
    /// panel that is still moving. Enter saves, Esc cancels, a click elsewhere saves.
    /// </summary>
    /// <param name="label">The name as shown: the text box takes its font, size and line.</param>
    /// <param name="width">How wide the text box is, centred where the name is (the name stays centred in it).</param>
    /// <param name="top">How far below the host's top edge the name's line starts, or null for the host's middle.</param>
    private void BeginRename(string id, string current, TextBlock label, double width, Panel host, double? top = null)
    {
        Steps.Note("rename");
        EndRename(save: true);
        double line = label.ActualHeight > 0 ? label.ActualHeight : Math.Ceiling(label.FontSize * 1.33);
        TextBox box = new()
        {
            Text = current,
            FontSize = label.FontSize,
            FontFamily = label.FontFamily,
            FontWeight = label.FontWeight,
            CharacterSpacing = label.CharacterSpacing,
            Width = width,
            Height = line,
            MinHeight = 0,
            MinWidth = 0,
            TextAlignment = TextAlignment.Center,
            IsSpellCheckEnabled = false,
            Tag = "solid",
        };
        StyleText(box, Colors.Transparent);
        box.Padding = new Thickness(0);
        box.VerticalContentAlignment = VerticalAlignment.Top;
        // Set on the box itself: through the box's resources (StyleText) the colour never reached it, and
        // selected letters looked like the rest.
        box.SelectionHighlightColor = new SolidColorBrush(PadColors.TextSelection);
        box.HorizontalAlignment = HorizontalAlignment.Center;
        // The outline, a little larger than the line, taking no clicks. Its faint dark fill keeps the text
        // cursor seen: WinUI draws it in the inverse of the colour under it, which on a folder's grey panel is
        // grey too (measured: 124,129,131 under a cursor of 131,126,124).
        Border frame = new()
        {
            Width = width + 2 * RenameFrameX,
            Height = line + 2 * RenameFrameY,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(PadColors.Line(0.6)),
            Background = new SolidColorBrush(PadColors.NameFill),
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false,
        };
        if (top is { } y)
        {
            box.VerticalAlignment = frame.VerticalAlignment = VerticalAlignment.Top;
            // Wider than a narrow tile: the room at the sides keeps it from being cut off.
            box.Margin = new Thickness(-60, y, -60, 0);
            frame.Margin = new Thickness(-60, y - RenameFrameY, -60, 0);
        }
        else box.VerticalAlignment = frame.VerticalAlignment = VerticalAlignment.Center;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                EndRename(save: true);
            }
            else if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                EndRename(save: false);
            }
        };
        box.LostFocus += (_, _) =>
        {
            if (_renameBox == box) EndRename(save: true);
        };
        HideClearButton(box);
        _renameBox = box;
        _renameFrame = frame;
        _renameId = id;
        if (id == _openFolder) _folderName.Opacity = 0;
        host.Children.Add(frame);
        host.Children.Add(box);
        // The keyboard once the box is ready: asked for straight away, a new folder's box (in a panel
        // just shown) didn't get it, so it had no text cursor and typing went nowhere until clicked.
        void TakeKeyboard()
        {
            if (_renameBox != box) return;
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        }
        if (box.IsLoaded) TakeKeyboard();
        else box.Loaded += (_, _) => TakeKeyboard();
    }

    /// <summary>The outline's room around the name's line, left and right and above and below.</summary>
    private const double RenameFrameX = 6, RenameFrameY = 3;

    /// <summary>
    /// Windows' clear button (×) out of a text box, taking no room: it showed while the box had the keyboard,
    /// which moved the text beside it, and Esc or a selection does its job. Call once, before the box is focused.
    /// </summary>
    private static void HideClearButton(TextBox box)
    {
        bool done = false;
        bool Hide()
        {
            if (done) return true;
            if (FindNamed(box, "DeleteButton") is not { } button) return false;
            button.MaxWidth = 0;
            button.Opacity = 0;
            button.IsHitTestVisible = false;
            if (button is Control control) control.IsTabStop = false;
            return done = true;
        }
        if (Hide()) return;
        // Windows makes the button only when it is first to show (focused, with text): it is hidden in the same
        // layout pass, before it is ever drawn. Looked for only while the box has the keyboard.
        void Wait(object? sender, object e)
        {
            if (Hide()) box.LayoutUpdated -= Wait;
        }
        box.GotFocus += (_, _) =>
        {
            if (done) return;
            box.LayoutUpdated -= Wait;
            box.LayoutUpdated += Wait;
        };
        box.LostFocus += (_, _) => box.LayoutUpdated -= Wait;
    }

    private void EndRename(bool save)
    {
        if (_renameBox is not { } box || _renameId is not { } id) return;
        Steps.Note("rename ends");
        _renameBox = null;
        _renameId = null;
        (box.Parent as Panel)?.Children.Remove(box);
        if (_renameFrame is { } frame) (frame.Parent as Panel)?.Children.Remove(frame);
        _renameFrame = null;
        _folderName.Opacity = 1;
        _renameTile?.ShowLabel(true);
        _renameTile = null;
        if (save && box.Text.Trim().Length > 0)
        {
            _board.SetName(id, box.Text);
            _board.Save();
            if (_tiles.TryGetValue(id, out Tile? tile)) tile.Tag = null;
            if (_folderTiles.TryGetValue(id, out Tile? inner)) inner.Tag = null;
            PlaceTiles(animate: false);
            if (_openFolder != null) LayoutFolder();
        }
        if (IsOpen && !_closing) FocusSearch();
    }

    /// <summary>Quitting: a name being changed is kept.</summary>
    public void FinishRename() => EndRename(save: true);

    /// <summary>Rename for a tile on the grid or in a folder: the box sits where its label is.</summary>
    private void BeginRenameTile(Tile tile)
    {
        if (_board.Get(tile.Id) is not { } item) return;
        // Just opened or put in view: laid out before its label's place is read.
        tile.UpdateLayout();
        double top = tile.Label.TransformToVisual(tile).TransformPoint(new Point(0, 0)).Y;
        BeginRename(item.Id, item.Name, tile.Label, Math.Max(tile.Label.ActualWidth + 12, 140 * tile.Text.Size / Tile.LabelSize), tile, top);
        _renameTile = tile;
        tile.ShowLabel(false);
    }
}

/// <summary>Chinese headings use bold, since Microsoft YaHei UI has no semibold.</summary>
internal static class Strings2
{
    public static void Heading(TextBlock text) => PersonalApps.Strings.Headings(text);
}
