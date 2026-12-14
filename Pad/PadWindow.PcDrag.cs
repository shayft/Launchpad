using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PersonalApps;
using Windows.Foundation;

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
        /// <summary>What holds the place under the pointer: the tabs, the path, the navigation pane (none for a row).</summary>
        public Panel? TargetHolder;
    }

    /// <summary>
    /// The box being drawn to pick rows: where it started (in the rows' own space), what was picked before it (with
    /// Ctrl), and the rows it touches, of which list (the folder read again meanwhile makes another).
    /// </summary>
    private sealed class PcBandState
    {
        public required Point Start;
        public required Border Box;
        public required HashSet<string> Before;
        public int From = -1, To = -1;
        public List<PcRowData>? Rows;
    }

    private PcDragState? _pcDrag;
    private readonly List<(Panel Holder, FrameworkElement Element, Func<string> Path)> _pcDropTargets = new();
    private PcBandState? _pcBand;

    private bool PcDragging => _pcDrag?.Moving == true;

    /// <summary>A place items can be dropped on: a tab, a part of the path, a navigation item, in what holds it.</summary>
    private void PcDropTarget(Panel holder, FrameworkElement element, Func<string> path) => _pcDropTargets.Add((holder, element, path));

    /// <summary>
    /// The places in the tabs, the path or the navigation pane emptied, made again: those gone with them. Those gone
    /// were found by WinUI's XamlRoot, which a place taken out keeps: none went (511 after 100 paths, 14 Dec 2026), and
    /// each place made read every one's.
    /// </summary>
    private void PcClearTargets(Panel holder)
    {
        holder.Children.Clear();
        _pcDropTargets.RemoveAll(t => t.Holder == holder);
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
                PcBandMove(e.GetCurrentPoint(_pcRowsHost).Position);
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
                PcDragOut(d);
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
        TextBlock label = new() { FontSize = 13, Foreground = PadBrushes.Text, VerticalAlignment = VerticalAlignment.Center };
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
        Panel? holder = null;
        // Only the panel, where the rows and the places are (and the pointer, see the caller): the whole window's tree was
        // looked through at each step, up to twice as long (14 Dec 2026).
        foreach (UIElement hit in VisualTreeHelper.FindElementsInHostCoordinates(p, _folderPanel))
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
                holder = found.Holder;
                break;
            }
        }
        // Never into a folder being dragged, or into its own folder.
        if (target != null && d.Items.Any(i => FileOps.IsInside(target, i.FullPath) || SamePath(i.Folder, target))) target = null;
        if (target == d.Target) return;
        PcDragMark(d, false);
        d.Target = target;
        d.TargetElement = target == null ? null : element;
        d.TargetHolder = target == null ? null : holder;
        PcDragMark(d, true);
        PcDragLabel(d);
    }

    private void PcDragMark(PcDragState d, bool on)
    {
        if (d.TargetElement is null) return;
        if (_pcPool.FirstOrDefault(s => ReferenceEquals(s.Row, d.TargetElement)) is { } slot)
        {
            if (on)
            {
                slot.Highlight.Background = PadBrushes.Hover;
                slot.ShowsHover = true;
            }
            else PcHighlight(slot);
        }
        else if (d.TargetElement is Border b) b.Background = on ? PadBrushes.Hover : PadBrushes.Clear;
        if (on) return;
        // A tab gets its own background back: made again, only when it was a tab (every row passed over made the tabs
        // anew, 0.47 ms with two, 14 Dec 2026). The navigation pane's mark is put back.
        if (d.TargetHolder == _pcTabStrip) PcTabs(again: true);
        PcNavMarks();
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
    /// Out of the panel: the items go on as Windows' own drag, as Explorer's, which any program takes, and the Launchpad
    /// steps aside so the program under the pointer can be seen and takes the drop (see <see cref="ShellCommands.DragOut"/>).
    /// </summary>
    private async void PcDragOut(PcDragState d)
    {
        _pcDrag = null;
        if (d.Ghost != null) _overlay.Children.Remove(d.Ghost);
        PcDragMark(d, false);
        _pcRowsHost.ReleasePointerCaptures();
        Steps.Note("pc drag out");
        List<string> paths = d.Items.Select(i => i.FullPath).ToList();
        Close(returnFocus: false);
        // Windows' drag holds this thread, and WinUI's work on it, until the drop: so the Launchpad steps aside first, or
        // the drop would land on its own window, faded out but still there (13 Dec 2026).
        long until = Environment.TickCount64 + 1000;
        while (!IsCloaked(Handle) && Environment.TickCount64 < until) await Task.Delay(15);
        // Opened again meanwhile: no drag.
        if (IsOpen && !_closing) return;
        if (!ShellCommands.DragOut(Handle, paths)) ThisApp.Log("pc drag out: Windows made nothing to drag");
        Steps.Note("pc drag out ends");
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
        _pcBand = new PcBandState { Start = start, Box = box, Before = CtrlDown() ? new(_pc.Tab.Picked, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase) };
        _pcRowsHost.CapturePointer(e.Pointer);
    }

    /// <param name="p">Where the pointer is, in the rows' own space.</param>
    private void PcBandMove(Point p)
    {
        if (_pcBand is not { } band || _pc is not { } pc) return;
        double left = Math.Min(band.Start.X, p.X), top = Math.Min(band.Start.Y, p.Y), height = Math.Abs(p.Y - band.Start.Y);
        band.Box.Margin = new Thickness(left, top, 0, 0);
        band.Box.Width = Math.Abs(p.X - band.Start.X);
        band.Box.Height = height;
        double rowH = PcRowH;
        int from = Math.Max(0, (int)(top / rowH)), to = Math.Min(pc.Rows.Count - 1, (int)((top + height) / rowH));
        // Picked again only when it touches other rows: most steps of the pointer don't leave a row.
        if (from == band.From && to == band.To && band.Rows == pc.Rows) return;
        (band.From, band.To, band.Rows) = (from, to, pc.Rows);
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
