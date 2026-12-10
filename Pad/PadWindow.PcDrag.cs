using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PersonalApps;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;

namespace Launchpad.Pad;

/// <summary>
/// Dragging in a folder from the PC, as in Explorer (Gu, 10 Dec 2026): rows dragged onto a folder (a row, a tab, a
/// part of the path, an item of the navigation pane) move there, or are copied with Ctrl, or when they come from
/// another drive (Shift moves them anyway); dragged out of the panel, they leave the Launchpad, which steps aside so
/// they can be dropped into another program; a box drawn from the empty space picks what it touches. Windows' own
/// copying does the work, with its progress and its questions.
/// </summary>
internal sealed partial class PadWindow
{
    private sealed class PcDragState
    {
        public required List<PcEntry> Items;
        public required Point Start;
        public required Pointer Pointer;
        public Border? Ghost;
        public TextBlock? Label;
        public bool Moving;
        public string? Target;
        public FrameworkElement? TargetElement;
    }

    private PcDragState? _pcDrag;
    private readonly List<(FrameworkElement Element, Func<string> Path)> _pcDropTargets = new();
    /// <summary>The box being drawn to pick rows, from where it started (in the rows' own space).</summary>
    private (Point Start, Border Box, HashSet<string> Before)? _pcBand;

    private bool PcDragging => _pcDrag?.Moving == true;

    /// <summary>A place items can be dropped on: a tab, a part of the path, a navigation item.</summary>
    private void PcDropTarget(FrameworkElement element, Func<string> path)
    {
        _pcDropTargets.RemoveAll(t => t.Element.XamlRoot == null && !ReferenceEquals(t.Element, element));
        _pcDropTargets.Add((element, path));
    }

    /// <summary>A press on a row: it may become a drag once the pointer has moved a little with the button held.</summary>
    private void PcDragPressed(PcListRow slot, PointerRoutedEventArgs e)
    {
        if (_pc is not { } pc || slot.Entry is not { } entry) return;
        List<PcEntry> items = pc.Tab.Picked.Contains(entry.FullPath) ? PcPicked() : new() { entry };
        _pcDrag = new PcDragState { Items = items, Start = e.GetCurrentPoint(_root).Position, Pointer = e.Pointer };
        _pcRowsHost.CapturePointer(e.Pointer);
    }

    private void HookPcDrag()
    {
        _pcRowsHost.PointerMoved += (_, e) =>
        {
            if (_pcBand != null)
            {
                PcBandMove(e);
                return;
            }
            if (_pcDrag is not { } d) return;
            Point p = e.GetCurrentPoint(_root).Position;
            if (!d.Moving)
            {
                if (Math.Abs(p.X - d.Start.X) < 6 && Math.Abs(p.Y - d.Start.Y) < 6) return;
                if (d.Items.Any(i => i.IsDrive)) return;
                PcDragBegin(d);
            }
            Canvas.SetLeft(d.Ghost, p.X + 14);
            Canvas.SetTop(d.Ghost, p.Y + 10);
            // Out of the panel: out of the Launchpad, into whichever program is under it.
            if (!_folderPanelRect.Contains(p))
            {
                PcDragOut(d, e);
                return;
            }
            PcDragOver(d, p);
        };
        _pcRowsHost.PointerReleased += (_, e) =>
        {
            if (_pcBand != null)
            {
                PcBandEnd();
                return;
            }
            if (_pcDrag is not { } d) return;
            _pcRowsHost.ReleasePointerCaptures();
            _pcDrag = null;
            if (d.Moving)
            {
                e.Handled = true;
                PcDragEnd(d, drop: true);
            }
        };
        _pcRowsHost.PointerCaptureLost += (_, _) =>
        {
            if (_pcBand != null) PcBandEnd();
            if (_pcDrag is { } d)
            {
                _pcDrag = null;
                if (d.Moving) PcDragEnd(d, drop: false);
            }
        };
    }

    private void PcDragBegin(PcDragState d)
    {
        d.Moving = true;
        Steps.Note("pc drag");
        PcEntry first = d.Items[0];
        StackPanel inside = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        inside.Children.Add(PcIcon(first.FullPath, 20));
        TextBlock label = new() { FontSize = 13, Foreground = new SolidColorBrush(PadColors.Text), VerticalAlignment = VerticalAlignment.Center };
        inside.Children.Add(label);
        d.Label = label;
        d.Ghost = new Border
        {
            Child = inside,
            Padding = new Thickness(10, 6, 12, 6),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(230, 60, 60, 66)),
            BorderBrush = new SolidColorBrush(PadColors.Line(0.25)),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
        };
        PcDragLabel(d);
        _overlay.Children.Add(d.Ghost);
    }

    /// <summary>The ghost says what letting go would do: how many, and "→ Copy to"/"→ Move to" the folder under the pointer.</summary>
    private void PcDragLabel(PcDragState d)
    {
        if (d.Label == null || _pc is not { } pc) return;
        string what = d.Items.Count == 1 ? ShownName(d.Items[0]) : string.Format(Strings.Get("Items"), d.Items.Count);
        if (d.Target == null)
        {
            d.Label.Text = what;
            return;
        }
        string verb = PcDropCopies(d, d.Target) ? "CopyTo" : "MoveTo";
        d.Label.Text = $"{what}   {Strings.Get(verb).TrimEnd('…')} {PcFolderName(pc, d.Target)}";
    }

    /// <summary>As Explorer decides: Ctrl copies, Shift moves, otherwise moving on the same drive and copying to another.</summary>
    private static bool PcDropCopies(PcDragState d, string target)
    {
        if (CtrlDown()) return true;
        if (ShiftDown()) return false;
        return !string.Equals(Path.GetPathRoot(d.Items[0].FullPath), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What is under the pointer: a folder's row not being dragged, or a tab, a part of the path, a navigation item.</summary>
    private void PcDragOver(PcDragState d, Point p)
    {
        string? target = null;
        FrameworkElement? element = null;
        foreach (UIElement hit in VisualTreeHelper.FindElementsInHostCoordinates(p, _root))
        {
            if (_pcPool.FirstOrDefault(s => ReferenceEquals(s.Row, hit)) is { Entry: { IsFolder: true } e } slot && !d.Items.Any(i => SamePath(i.FullPath, e.FullPath)))
            {
                target = e.FullPath;
                element = slot.Row;
                break;
            }
            if (_pcDropTargets.FirstOrDefault(t => ReferenceEquals(t.Element, hit)) is { Element: not null } found && found.Path() is { Length: > 0 } path)
            {
                target = path;
                element = found.Element;
                break;
            }
        }
        // Never into a folder being dragged, or into its own folder.
        if (target != null && d.Items.Any(i => FileOps.IsInside(target, i.FullPath) || SamePath(i.Folder, target))) target = null;
        if (target == d.Target) return;
        PcDragMark(d, false);
        d.Target = target;
        d.TargetElement = target == null ? null : element;
        PcDragMark(d, true);
        PcDragLabel(d);
    }

    private void PcDragMark(PcDragState d, bool on)
    {
        if (d.TargetElement is null) return;
        if (_pcPool.FirstOrDefault(s => ReferenceEquals(s.Row, d.TargetElement)) is { } slot)
        {
            if (on) slot.Highlight.Background = new SolidColorBrush(PadColors.Hover);
            else PcHighlight(slot);
        }
        else if (d.TargetElement is Border b) b.Background = new SolidColorBrush(on ? PadColors.Hover : Colors.Transparent);
        if (!on)
        {
            PcTabs();
            PcNavMarks();
        }
    }

    private async void PcDragEnd(PcDragState d, bool drop)
    {
        if (d.Ghost != null) _overlay.Children.Remove(d.Ghost);
        PcDragMark(d, false);
        if (!drop || d.Target is not { } target || _pc is not { } pc) return;
        List<string> paths = d.Items.Select(i => i.FullPath).ToList();
        bool copy = PcDropCopies(d, target);
        Steps.Note(copy ? "pc drop: copy" : "pc drop: move");
        int done = copy
            ? (await PcRun(() => FileOps.Copy(Handle, paths, target)))?.Count ?? 0
            : (await PcRun(() => FileOps.Move(Handle, paths, target)))?.Count ?? 0;
        await PcRefreshAsync(null);
        // Nothing said when cancelled; the panel may have closed meanwhile (its name is from the one dropped in).
        if (done > 0 && IsOpen) ShowToast($"{Strings.Get(copy ? "Copied" : "Moved")}: {PcFolderName(pc, target)}");
    }

    /// <summary>
    /// Out of the panel: the items go on as a drag of Windows' own, which any program takes, and the Launchpad steps
    /// aside so the program under the pointer can be seen.
    /// </summary>
    private async void PcDragOut(PcDragState d, PointerRoutedEventArgs e)
    {
        _pcDrag = null;
        if (d.Ghost != null) _overlay.Children.Remove(d.Ghost);
        PcDragMark(d, false);
        Steps.Note("pc drag out");
        List<string> paths = d.Items.Select(i => i.FullPath).ToList();
        List<IStorageItem> items = new();
        foreach (string p in paths)
        {
            try
            {
                items.Add(Directory.Exists(p) ? await StorageFolder.GetFolderFromPathAsync(p) : await StorageFile.GetFileFromPathAsync(p));
            }
            catch (Exception) { }
        }
        if (items.Count == 0) return;
        TypedEventHandler<UIElement, DragStartingEventArgs> starting = null!;
        starting = (_, args) =>
        {
            _pcRowsHost.DragStarting -= starting;
            args.Data.SetStorageItems(items);
            args.Data.RequestedOperation = DataPackageOperation.Copy | DataPackageOperation.Move | DataPackageOperation.Link;
            args.AllowedOperations = DataPackageOperation.Copy | DataPackageOperation.Move | DataPackageOperation.Link;
            // The Launchpad steps aside, so the drop lands in the window under it.
            DispatcherQueue.TryEnqueue(() => Close(returnFocus: false));
        };
        _pcRowsHost.DragStarting += starting;
        try
        {
            await _pcRowsHost.StartDragAsync(e.GetCurrentPoint(_pcRowsHost));
        }
        catch (Exception ex)
        {
            ThisApp.Log($"pc drag out: {ex.Message}");
        }
    }

    // A box drawn from the empty space picks the rows it touches (with Ctrl, as well as those picked before).

    private void PcStartBand(PointerRoutedEventArgs e)
    {
        if (_pc == null || !e.GetCurrentPoint(_pcRowsHost).Properties.IsLeftButtonPressed) return;
        Point start = e.GetCurrentPoint(_pcRowsHost).Position;
        Border box = new()
        {
            Background = new SolidColorBrush(PadColors.Field(0.10)),
            BorderBrush = new SolidColorBrush(PadColors.Line(0.45)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Width = 0,
            Height = 0,
        };
        _pcRowsHost.Children.Add(box);
        _pcBand = (start, box, CtrlDown() ? new(_pc.Tab.Picked, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase));
        _pcRowsHost.CapturePointer(e.Pointer);
    }

    private void PcBandMove(PointerRoutedEventArgs e)
    {
        if (_pcBand is not { } band || _pc is not { } pc) return;
        Point p = e.GetCurrentPoint(_pcRowsHost).Position;
        double left = Math.Min(band.Start.X, p.X), top = Math.Min(band.Start.Y, p.Y);
        band.Box.Margin = new Thickness(left, top, 0, 0);
        band.Box.Width = Math.Abs(p.X - band.Start.X);
        band.Box.Height = Math.Abs(p.Y - band.Start.Y);
        double rowH = PcRowH;
        int from = Math.Max(0, (int)(top / rowH)), to = Math.Min(pc.Rows.Count - 1, (int)((top + band.Box.Height) / rowH));
        pc.Tab.Picked.Clear();
        pc.Tab.Picked.UnionWith(band.Before);
        for (int i = from; i <= to; i++) if (pc.Rows[i].Entry is { } r) pc.Tab.Picked.Add(r.FullPath);
        PcHighlightAll();
        PcStatusText();
    }

    private void PcBandEnd()
    {
        if (_pcBand is not { } band) return;
        _pcBand = null;
        _pcRowsHost.Children.Remove(band.Box);
        _pcRowsHost.ReleasePointerCaptures();
        PcPreviewSoon();
    }
}
