using Launchpad.Model;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PersonalApps;
using System.Numerics;
using Windows.Foundation;

namespace Launchpad.Pad;

/// <summary>
/// Moving things. Dragging works at any time, with no wiggling edit mode: press and move 6 px, and
/// the item darkens and follows the pointer; 0.3 s at a new place, and the others make room. Held over
/// another item for 0.4 s, letting go makes a folder; held over a folder for 0.65 s, the folder opens
/// and the item can be put in its place there. Held near the left or right edge for 0.5 s, the page
/// turns, and keeps turning every 0.8 s.
/// </summary>
internal sealed partial class PadWindow
{
    private sealed class DragState
    {
        public required string Id;
        public required Tile Ghost;
        public required string Snapshot;
        public Point Grab;
        public int Page;
        public int Insert;
        /// <summary>The place it is held at, and the 0.3 s until the others make room there.</summary>
        public int NextInsert;
        public DispatcherQueueTimer? InsertTimer;
        public bool ExtraPage;
        public string? Hover;
        public string? Target;
        public DispatcherQueueTimer? HoverTimer;
        /// <summary>Until the folder it is held over opens.</summary>
        public DispatcherQueueTimer? SpringTimer;
        /// <summary>That folder opened under it: until the pointer has been on its panel, being beside it doesn't close it.</summary>
        public bool Sprung, SpringOpened;
        public DispatcherQueueTimer? EdgeTimer;
        public int EdgeDirection;
        /// <summary>Still inside the open folder's panel: it reorders the folder.</summary>
        public bool InFolder;
        public int FolderInsert;
        /// <summary>
        /// Picked up from a page: that page, the pages with its place still open, and which pages were full. The
        /// items after it move forward only once it has left that page (or gone into a folder), and back if it
        /// returns; null when it came out of a folder.
        /// </summary>
        public int Source = -1;
        public List<List<string>>? Open;
        public bool[]? WasFull;
        public bool ClosedUp;
    }

    private DragState? _drag;

    /// <summary>Something is being dragged: a read of the Apps folder waits until it is dropped.</summary>
    public bool Dragging => _drag != null;
    private Tile? _pressTile;
    private Point _pressAt;

    /// <summary>Where and when a click on a tile was last let go (see <see cref="SecondOfDoubleClick"/>).</summary>
    private Point _clickAt;
    private long _clickMs = long.MinValue / 2;

    /// <summary>
    /// The second press of a double-click: one click already opened the item, so it does nothing. On a
    /// folder it landed beside the panel and shut it again, or on whatever the panel had put under the
    /// pointer (a review's finding, 26 Nov 2026).
    /// </summary>
    private bool SecondOfDoubleClick(PointerRoutedEventArgs e)
    {
        if (Environment.TickCount64 - _clickMs > GetDoubleClickTime()) return false;
        Point p = e.GetCurrentPoint(_root).Position;
        return Math.Abs(p.X - _clickAt.X) < 6 && Math.Abs(p.Y - _clickAt.Y) < 6;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private void OnTilePressed(Tile tile, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(_root);
        if (!point.Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        // Fading out, or the second press of a double-click: the item is open already.
        if (!IsOpen || _closing || SecondOfDoubleClick(e)) return;
        if (_renameBox != null) EndRename(save: true);
        // A press while the pages slide stops them, like a press on empty space; it doesn't take
        // the tile that happens to be passing under the pointer.
        if (_openFolder == null && !_resultsShown && _swipe == null && _drag == null && PagesMoving)
        {
            BeginSwipe(e, caught: true);
            return;
        }
        _pressTile = tile;
        _pressAt = point.Position;
        Press(tile);
        // The window's root holds the pointer, so the drag carries on whatever moves under it.
        _root.CapturePointer(e.Pointer);
    }

    private void OnRootMoved(object sender, PointerRoutedEventArgs e)
    {
        InputSeen();
        if (_swipe != null)
        {
            SwipeTo(e.GetCurrentPoint(_root).Position);
            return;
        }
        if (_pressTile == null) return;
        Point p = e.GetCurrentPoint(_root).Position;
        if (_drag == null)
        {
            if (Math.Abs(p.X - _pressAt.X) < 6 && Math.Abs(p.Y - _pressAt.Y) < 6) return;
            BeginDrag(_pressTile);
            if (_drag == null) return;
        }
        DragTo(p);
    }

    private void OnRootReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_swipe != null)
        {
            Swipe s = _swipe;
            // Cleared first, for the same reason as below.
            _swipe = null;
            _root.ReleasePointerCaptures();
            EndSwipe(s, released: true);
            return;
        }
        if (_pressTile == null) return;
        Tile tile = _pressTile;
        // Cleared first: letting go of the pointer raises "capture lost" at once, which must not end the drag a second time.
        _pressTile = null;
        bool dragging = _drag != null;
        Press(null);
        if (dragging) Drop();
        _root.ReleasePointerCaptures();
        if (dragging || _board.Get(tile.Id) is not { } item) return;
        _clickAt = _pressAt;
        _clickMs = Environment.TickCount64;
        // In the hidden apps' panel a click shows the app again rather than opening it.
        if (HiddenOpen && _folderTiles.TryGetValue(item.Id, out Tile? inPanel) && inPanel == tile) ShowHidden(item.Id);
        else Launch(item, "");
    }

    /// <summary>The pointer was taken away mid-press (another window, a menu): a drag ends where it is.</summary>
    private void OnRootCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_swipe != null)
        {
            Swipe s = _swipe;
            _swipe = null;
            EndSwipe(s, released: false);
            return;
        }
        if (_pressTile == null) return;
        _pressTile = null;
        Press(null);
        if (_drag != null) Drop();
    }

    private void BeginDrag(Tile tile)
    {
        if (_board.Get(tile.Id) is not { } item) return;
        bool inFolder = _openFolder != null && _folderTiles.ContainsKey(tile.Id);
        (int page, int index) = _board.Find(item.Id);
        // Neither in the open panel nor on a page (gone meanwhile): nothing to drag. Checked before the
        // dragged copy is made: made first, it stayed on screen, and every move made another.
        if (!inFolder && page < 0)
        {
            _pressTile = null;
            Press(null);
            _root.ReleasePointerCaptures();
            return;
        }
        Steps.Note("drag");
        Point origin = tile.TransformToVisual(_root).TransformPoint(new Point(0, 0));
        Tile ghost = new(item.Id) { IsHitTestVisible = false };
        ghost.Build(_board, item, tile.Width, tile.Height, _m.Icon, _m.LabelW, Plain, _m.Scale, text: tile.Text);
        Canvas.SetLeft(ghost, origin.X);
        Canvas.SetTop(ghost, origin.Y);
        _overlay.Children.Add(ghost);
        Press(null);
        // Dark for as long as it is held, at its own size with its name, as on macOS.
        ghost.Pressed = true;
        DragState drag = new() { Id = item.Id, Ghost = ghost, Snapshot = _board.Snapshot(), Grab = new Point(_pressAt.X - origin.X, _pressAt.Y - origin.Y) };
        SelectTile(null);
        if (inFolder)
        {
            drag.InFolder = true;
            drag.FolderInsert = PanelData(_openFolder)!.Items.FindIndex(x => string.Equals(x, item.Id, StringComparison.OrdinalIgnoreCase));
            _drag = drag;
            LayoutFolder(animate: true);
        }
        else
        {
            drag.Page = drag.Source = page;
            drag.Insert = index;
            _drag = drag;
            // Taken off the page, its place left open: nothing moves until it is held somewhere else, and nothing on
            // other pages while it stays on this one (Gu, 11 Dec 2026: the next page's first icon was moved over at
            // once, and flew back when the icon was let go on its own page).
            drag.WasFull = _board.Pick(item.Id);
            drag.Open = _board.CopyPages();
            PlaceTiles(animate: false);
        }
    }

    private void DragTo(Point p)
    {
        DragState d = _drag!;
        Canvas.SetLeft(d.Ghost, p.X - d.Grab.X);
        Canvas.SetTop(d.Ghost, p.Y - d.Grab.Y);
        if (d.InFolder)
        {
            FolderDragTo(d, p);
            return;
        }
        EdgeCheck(d, p);
        int col = (int)Math.Floor((p.X - _m.GridLeft) / _m.CellW), row = (int)Math.Floor((p.Y - _m.GridTop) / _m.CellH);
        if (col < 0 || col >= _m.Cols || row < 0 || row >= _m.Rows)
        {
            StayPut(d);
            ClearHover(d);
            return;
        }
        int slot = row * _m.Cols + col;
        List<string> ids = d.Page < _board.Layout.Pages.Count ? _board.Layout.Pages[d.Page] : [];
        // The page as shown, its items with the gap where this one would go (see SlotsFor), worked out at each move
        // of the pointer without copying the page.
        int gap = Math.Clamp(d.Insert, 0, ids.Count);
        if (slot > ids.Count)
        {
            // Empty space: the end of this page.
            ClearHover(d);
            SetInsert(d, ids.Count);
            return;
        }
        if (slot == gap)
        {
            ClearHover(d);
            return;
        }
        int index = slot < gap ? slot : slot - 1;
        string over = ids[index];
        Point cell = _m.Cell(slot);
        double blockHeight = _m.Icon + _m.Text.Gap + _m.Text.Line + 2 * _m.Text.Pad;
        double plateTop = cell.Y + (_m.CellH - blockHeight) / 2 + _m.Text.Pad, plateLeft = cell.X + (_m.CellW - _m.Icon) / 2;
        double inset = _m.Icon * 0.1;
        // Between the icons the others make room; on one, it may become a folder.
        bool onPlate = p.X >= plateLeft + inset && p.X <= plateLeft + _m.Icon - inset && p.Y >= plateTop + inset && p.Y <= plateTop + _m.Icon - inset;
        // Folders can't hold folders.
        if (onPlate && !d.Id.StartsWith("folder:"))
        {
            StayPut(d);
            StartHover(d, over);
            return;
        }
        ClearHover(d);
        SetInsert(d, index + (p.X > cell.X + _m.CellW / 2 ? 1 : 0));
    }

    /// <summary>
    /// Away from the page it was picked up from, the items after its place move forward across the pages that were
    /// full, as if it had gone; back on that page, they are as they were. Called before its page changes or it goes
    /// into a folder; places nothing.
    /// </summary>
    private void LeaveSource(DragState d, bool away)
    {
        if (d.Open == null || d.WasFull == null || away == d.ClosedUp) return;
        if (away) _board.CloseUpAfter(d.WasFull);
        else _board.SetPages(d.Open);
        d.ClosedUp = away;
    }

    /// <summary>Where each item of a page is shown: in order, with a gap where a dragged item would go.</summary>
    private List<string?> SlotsFor(int page, List<string> ids)
    {
        List<string?> slots = new(ids);
        if (_drag is { InFolder: false } d && d.Page == page) slots.Insert(Math.Clamp(d.Insert, 0, slots.Count), null);
        return slots;
    }

    /// <summary>
    /// The others make room once it has been held at a new place for 0.3 s, as on macOS: at once, an
    /// icon aimed at from the left slid away before the pointer was on it (a review's finding, 26 Nov 2026).
    /// </summary>
    private void SetInsert(DragState d, int insert)
    {
        int now = d.InFolder ? d.FolderInsert : d.Insert;
        if (insert == now)
        {
            StayPut(d);
            return;
        }
        if (d.InsertTimer != null && insert == d.NextInsert) return;
        d.InsertTimer?.Stop();
        d.NextInsert = insert;
        d.InsertTimer = After(300, () =>
        {
            if (_drag == d) MakeRoom(d);
        });
    }

    /// <summary>The place it is held at becomes the place it goes.</summary>
    private void MakeRoom(DragState d)
    {
        if (d.InsertTimer == null) return;
        StayPut(d);
        if (d.InFolder)
        {
            d.FolderInsert = d.NextInsert;
            LayoutFolder(animate: true);
            return;
        }
        d.Insert = d.NextInsert;
        PlaceTiles(animate: true);
    }

    /// <summary>No making room for now.</summary>
    private static void StayPut(DragState d)
    {
        d.InsertTimer?.Stop();
        d.InsertTimer = null;
    }

    private void StartHover(DragState d, string id)
    {
        if (string.Equals(d.Hover, id, StringComparison.OrdinalIgnoreCase)) return;
        ClearHover(d);
        d.Hover = id;
        d.HoverTimer = After(400, () =>
        {
            if (_drag != d || !string.Equals(d.Hover, id, StringComparison.OrdinalIgnoreCase)) return;
            d.Target = id;
            FindTile(id)?.SetTarget(true);
            // Both names would overlap, so both fade while letting go would make a folder.
            d.Ghost.ShowLabel(false);
            if (id.StartsWith("folder:")) d.SpringTimer = After(250, () => SpringOpen(d, id));
        });
    }

    /// <summary>
    /// A folder it is held over opens under it, as on macOS, and the drag goes on in there: let go, it
    /// goes where it is held; let go before the pointer has been on the panel, it goes to the end.
    /// </summary>
    private void SpringOpen(DragState d, string id)
    {
        if (_drag != d || !string.Equals(d.Target, id, StringComparison.OrdinalIgnoreCase) || _board.Folder(id) is not { } folder) return;
        ClearHover(d);
        StayPut(d);
        d.EdgeTimer?.Stop();
        d.EdgeDirection = 0;
        d.InFolder = d.Sprung = d.SpringOpened = true;
        d.FolderInsert = folder.Items.Count;
        OpenFolder(id);
        // The last of its pages, where the end is.
        _folderPage = FolderPages() - 1;
        LayoutFolder();
    }

    private void ClearHover(DragState d)
    {
        d.HoverTimer?.Stop();
        d.HoverTimer = null;
        d.SpringTimer?.Stop();
        d.SpringTimer = null;
        if (d.Target != null)
        {
            FindTile(d.Target)?.SetTarget(false);
            d.Ghost.ShowLabel(true);
        }
        d.Target = null;
        d.Hover = null;
    }

    private void EdgeCheck(DragState d, Point p)
    {
        int direction = p.X < 48 ? -1 : p.X > _m.W - 48 ? 1 : 0;
        if (direction == d.EdgeDirection) return;
        d.EdgeTimer?.Stop();
        d.EdgeDirection = direction;
        if (direction != 0) d.EdgeTimer = After(500, () => TurnPage(d));
    }

    /// <summary>Turns the page while an item is held at the edge. Dragging past the last page makes a new one.</summary>
    private void TurnPage(DragState d)
    {
        if (_drag != d || d.EdgeDirection == 0) return;
        int next = _page + d.EdgeDirection;
        int real = _board.Layout.Pages.Count;
        if (next < 0) return;
        if (next >= real)
        {
            if (d.ExtraPage || next > real) return;
            d.ExtraPage = true;
        }
        ClearHover(d);
        StayPut(d);
        LeaveSource(d, away: next != d.Source);
        d.Page = next;
        d.Insert = next < real ? _board.Layout.Pages[next].Count : 0;
        PlaceTiles(animate: true);
        GoToPage(next);
        d.EdgeTimer = After(800, () => TurnPage(d));
    }

    private void Drop()
    {
        DragState d = _drag!;
        Steps.Note("drop");
        // Let go before the others made room: it goes where it is held.
        if (d.InsertTimer != null)
        {
            StayPut(d);
            if (d.InFolder) d.FolderInsert = d.NextInsert;
            else d.Insert = d.NextInsert;
        }
        _drag = null;
        d.HoverTimer?.Stop();
        d.SpringTimer?.Stop();
        d.EdgeTimer?.Stop();
        Point ghostAt = new(Canvas.GetLeft(d.Ghost), Canvas.GetTop(d.Ghost));
        _overlay.Children.Remove(d.Ghost);
        if (d.InFolder)
        {
            FolderDrop(d, ghostAt);
            return;
        }
        if (d.Target != null)
        {
            FindTile(d.Target)?.SetTarget(false);
            // Into a folder: it has left its page.
            LeaveSource(d, away: true);
            bool made = _board.Folder(d.Target) == null;
            string? folder = _board.Combine(d.Target, d.Id);
            if (folder == null) _board.Insert(d.Page, d.Insert, d.Id);
            _board.Save();
            PlaceTiles(animate: true);
            // A new folder opens with its name selected, ready to type over.
            if (folder != null && made) OpenFolder(folder, rename: true);
            return;
        }
        _board.Insert(d.Page, d.Insert, d.Id);
        _board.Save();
        PlaceTiles(animate: true);
        if (_tiles.TryGetValue(d.Id, out Tile? tile))
        {
            (int page, _) = _board.Find(d.Id);
            if (page != _page) GoToPage(page);
            double x = Canvas.GetLeft(tile) + page * _m.W - _page * _m.W, y = Canvas.GetTop(tile);
            Motion2.SlideFrom(tile, new Vector2((float)(ghostAt.X - x), (float)(ghostAt.Y - y)));
        }
    }

    /// <summary>Esc while dragging puts everything back as it was.</summary>
    private void CancelDrag()
    {
        if (_drag == null) return;
        Steps.Note("drag taken back");
        DragState d = _drag;
        _drag = null;
        _pressTile = null;
        StayPut(d);
        d.HoverTimer?.Stop();
        d.SpringTimer?.Stop();
        d.EdgeTimer?.Stop();
        if (d.Target != null) FindTile(d.Target)?.SetTarget(false);
        _overlay.Children.Remove(d.Ghost);
        _root.ReleasePointerCaptures();
        _board.Restore(d.Snapshot);
        // The folder that opened under it closes again.
        if (d.SpringOpened && d.InFolder) CloseFolder();
        PlaceTiles(animate: false);
        if (_openFolder != null) LayoutFolder();
    }

    /// <summary>
    /// Files and folders dragged from Explorer. The Launchpad covers Explorer, so this works when the
    /// shortcut is pressed mid-drag; they go where they are let go, or at the end of the page.
    /// </summary>
    private void AcceptOutsideDrops()
    {
        _root.AllowDrop = true;
        _root.DragOver += (_, e) =>
        {
            if (_resultsShown || _openFolder != null || Editing || !e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems)) return;
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Link;
            e.DragUIOverride.Caption = Strings.Get("AddToLaunchpad");
            e.DragUIOverride.IsGlyphVisible = false;
        };
        _root.Drop += async (_, e) =>
        {
            if (_resultsShown || _openFolder != null || Editing || !e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems)) return;
            DragOperationDeferral deferral = e.GetDeferral();
            try
            {
                Point p = e.GetPosition(_root);
                int page = _page, index = DropIndex(p);
                IReadOnlyList<Windows.Storage.IStorageItem> items = await e.DataView.GetStorageItemsAsync();
                foreach (Windows.Storage.IStorageItem item in items)
                {
                    if (string.IsNullOrEmpty(item.Path)) continue;
                    AddFromOutside(item.Path, page, index++);
                }
            }
            catch (Exception ex)
            {
                ThisApp.Log($"drop: {ex.Message}");
            }
            finally
            {
                deferral.Complete();
            }
        };
    }

    /// <summary>The place on the current page under a point: before or after the item there, or the end of the page.</summary>
    private int DropIndex(Point p)
    {
        List<string> ids = _page < _board.Layout.Pages.Count ? _board.Layout.Pages[_page] : new List<string>();
        int col = (int)Math.Floor((p.X - _m.GridLeft) / _m.CellW), row = (int)Math.Floor((p.Y - _m.GridTop) / _m.CellH);
        if (col < 0 || col >= _m.Cols || row < 0 || row >= _m.Rows) return ids.Count;
        int slot = row * _m.Cols + col;
        if (slot >= ids.Count) return ids.Count;
        return slot + (p.X > _m.Cell(slot).X + _m.CellW / 2 ? 1 : 0);
    }
}
