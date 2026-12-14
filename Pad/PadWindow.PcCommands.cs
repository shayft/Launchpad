using Launchpad.Model;
using Launchpad.Search;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PersonalApps;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace Launchpad.Pad;

/// <summary>
/// Explorer's commands in a folder from the PC (Gu, 10 Dec 2026: "all the functions that i can do in explorer"):
/// picking (one click picks, a double-click opens; Ctrl+click, Shift+click and Ctrl+A pick), the menus (an item's in Windows 11's shape,
/// the empty space's, New, Sort, View, More), Explorer's keys, renaming in place, and each command. Copying, moving,
/// deleting and renaming are Windows' own (see FileOps), run off the window thread with the Launchpad kept open for
/// Windows' questions; Windows' complete menu and single commands run in the helper (see ShellCommands). A command
/// that opens a window of another program (Properties, Open with, Share…) closes the Launchpad, as opening an app does.
/// </summary>
internal sealed partial class PadWindow
{
    private TextBox? _pcRenameBox;
    private List<string> _pcRenamePaths = new();

    /// <summary>A name or path is being typed in the panel: the keys are the box's.</summary>
    private bool PcTypingBox => _pcRenameBox != null || _pcPathBox is { Visibility: Visibility.Visible, FocusState: not FocusState.Unfocused };

    private static bool ShiftDown() =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    // Picking.

    /// <summary>
    /// The items picked, in the rows' order. Only what is picked: the row with the keys' outline alone (the folder come
    /// back from, the first match while typing) isn't cut, copied, renamed or deleted, nor counted, as nothing is
    /// shown picked (Gu, 11 Dec 2026). Enter opens it (<see cref="PcPickedOrKeys"/>).
    /// </summary>
    /// <summary>While a left-pane folder's menu is open: what its commands act on, instead of what is picked in the list.</summary>
    private List<PcEntry>? _pcMenuTargets;

    private List<PcEntry> PcPicked()
    {
        if (_pcMenuTargets != null) return new(_pcMenuTargets);
        List<PcEntry> picked = new();
        if (_pc is not { } pc || pc.Tab.Picked.Count == 0) return picked;
        // The rows looked through until all are found: each row's path was looked up, picked or not (0.04 ms for 1,000
        // rows with nothing picked, 14 Dec 2026).
        HashSet<string> paths = pc.Tab.Picked;
        foreach (PcRowData r in pc.Rows)
            if (r.Entry is { } e && paths.Contains(e.FullPath))
            {
                picked.Add(e);
                if (picked.Count == paths.Count) break;
            }
        return picked;
    }

    /// <summary>What Enter opens: the items picked, or with none the row the keys are on, so the keys still move through folders.</summary>
    private List<PcEntry> PcPickedOrKeys()
    {
        List<PcEntry> picked = PcPicked();
        if (picked.Count == 0 && _pc is { } pc && pc.Tab.Current >= 0 && pc.Tab.Current < pc.Rows.Count && pc.Rows[pc.Tab.Current].Entry is { } current) picked.Add(current);
        return picked;
    }

    /// <summary>Something picked that can be cut, renamed or deleted: not This PC's drives.</summary>
    private bool PcCanChange => PcCanChangeIn(PcPicked());

    private bool PcCanChangeIn(List<PcEntry> picked) => _pc?.Path.Length > 0 && picked.Count > 0 && picked.All(e => !e.IsDrive);

    private bool PcCanMakeHere => _pc?.Path.Length > 0;

    private void PcPickNone()
    {
        if (_pc is not { } pc) return;
        pc.Tab.Picked.Clear();
        pc.Tab.Current = -1;
        PcHighlightAll();
        PcPreviewSoon();
    }

    private void PcPick(int index, bool add, bool range)
    {
        if (_pc is not { } pc || index < 0 || index >= pc.Rows.Count || pc.Rows[index].Entry is not { } e) return;
        PcTab tab = pc.Tab;
        // Only Shift's range starts from it: looking for it went through the rows at every click and key.
        int anchor = range ? PcAnchorRow(pc) : -1;
        if (anchor >= 0)
        {
            if (!add) tab.Picked.Clear();
            for (int i = Math.Min(anchor, index); i <= Math.Max(anchor, index); i++)
                if (pc.Rows[i].Entry is { } r) tab.Picked.Add(r.FullPath);
        }
        else if (add)
        {
            if (!tab.Picked.Remove(e.FullPath)) tab.Picked.Add(e.FullPath);
            tab.Anchor = e.FullPath;
        }
        else
        {
            tab.Picked.Clear();
            tab.Picked.Add(e.FullPath);
            tab.Anchor = e.FullPath;
        }
        tab.Current = index;
        PcHighlightAll();
        PcPreviewSoon();
    }

    private void PcPickAll(bool invert = false)
    {
        if (_pc is not { } pc) return;
        HashSet<string> all = new(pc.Rows.Where(r => r.Entry != null).Select(r => r.Entry!.FullPath), StringComparer.OrdinalIgnoreCase);
        if (invert) all.ExceptWith(pc.Tab.Picked);
        pc.Tab.Picked.Clear();
        pc.Tab.Picked.UnionWith(all);
        PcHighlightAll();
        PcPreviewSoon();
    }

    /// <summary>The row of the item a Shift range starts from, or -1 when it isn't listed (or there is none).</summary>
    private static int PcAnchorRow(PcView pc) =>
        pc.Tab.Anchor is { } anchor ? pc.Rows.FindIndex(r => r.Entry != null && SamePath(r.Entry.FullPath, anchor)) : -1;

    /// <summary>The keys' row moved: it is picked alone, or with Shift the range from where it started.</summary>
    private void PcMove(int step, bool range)
    {
        if (_pc is not { } pc) return;
        PcTab tab = pc.Tab;
        int target = PcFolder.Step(pc.Rows, tab.Current, step);
        if (target < 0 || pc.Rows[target].Entry is not { } entry) return;
        // Shift with no range started yet: it starts at the row the keys were on.
        if (!range || PcAnchorRow(pc) < 0)
            tab.Anchor = range && tab.Current >= 0 && tab.Current < pc.Rows.Count && pc.Rows[tab.Current].Entry is { } from ? from.FullPath : entry.FullPath;
        PcPick(target, add: false, range: range);
        PcScrollTo(target);
    }

    /// <summary>
    /// A row pressed, as in Explorer (Gu, 11 Dec 2026: "use double click to open files or folders"): it is picked at
    /// once, Ctrl adding it and Shift picking the range; one already among several picked stays with them until the
    /// button is let go, so they can all be dragged. The middle button opens a folder in a new tab; a press may start
    /// a drag (see .PcDrag).
    /// </summary>
    private void PcRowPressed(PcListRow slot, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(slot.Row).Properties;
        if (props.IsMiddleButtonPressed)
        {
            if (slot.Entry is { IsFolder: true } f) PcNewTab(f.FullPath, show: false);
            return;
        }
        if (!props.IsLeftButtonPressed || _pc is not { } pc || slot.Entry is not { } entry) return;
        EndPcRename(save: true);
        bool ctrl = CtrlDown(), shift = ShiftDown();
        if (ctrl || shift) PcPick(slot.Index, add: ctrl, range: shift);
        else if (!pc.Tab.Picked.Contains(entry.FullPath)) PcPick(slot.Index, add: false, range: false);
        PcDragPressed(slot, e);
    }

    /// <summary>A plain click let go without a drag: the row is picked alone, as in Explorer (one of several picked too).</summary>
    private void PcRowTapped(PcListRow slot, TappedRoutedEventArgs e)
    {
        if (CtrlDown() || ShiftDown() || PcDragging || slot.Entry == null) return;
        PcPick(slot.Index, add: false, range: false);
    }

    /// <summary>A double-click opens the row's item: a folder in the panel, a file with its app (the Launchpad closes).</summary>
    private void PcRowDoubleTapped(PcListRow slot)
    {
        if (CtrlDown() || ShiftDown() || PcDragging || slot.Entry is not { } entry) return;
        PcOpen(new() { entry });
    }

    /// <summary>Opens: a folder or drive in the panel (the first, if several), files with their usual apps, closing the Launchpad.</summary>
    private void PcOpen(List<PcEntry> entries)
    {
        if (entries.Count == 0) return;
        if (entries.FirstOrDefault(e => e.IsFolder) is { } folder && entries.All(e => e.IsFolder))
        {
            PcGo(folder.FullPath);
            return;
        }
        Steps.Note("open a pc folder's file");
        foreach (PcEntry e in entries.Where(e => !e.IsFolder).Take(15))
        {
            Apps.Launch("path:" + e.FullPath, null, admin: false);
            Usage.Opened(e.FullPath, _search.Text);
            Everything.CountRun(e.FullPath);
        }
        Close(returnFocus: false);
    }

    private void PcExplorer(string path)
    {
        Steps.Note("pc folder in explorer");
        if (path.Length == 0) path = "shell:MyComputerFolder";
        Apps.Launch("path:" + path, null, admin: false);
        Close(returnFocus: false);
    }

    // Running a change off the window thread: Windows' copy engine may show its progress or ask, owned by the Launchpad.

    private async Task<T?> PcRun<T>(Func<T> op)
    {
        IDisposable keep = KeepOpen();
        try
        {
            TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Thread thread = new(() =>
            {
                try
                {
                    done.SetResult(op());
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            }) { IsBackground = true, Name = "file operation" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return await done.Task;
        }
        catch (Exception e)
        {
            ThisApp.Log($"pc folder change: {e.Message}");
            ShowToast(e.Message);
            return default;
        }
        finally
        {
            keep.Dispose();
        }
    }

    private List<string> PcPaths() => PcPicked().Select(e => e.FullPath).ToList();

    // Cut, copy, paste, delete, undo.

    private async void PcCopy(bool cut)
    {
        List<string> paths = PcPaths();
        if (paths.Count == 0) return;
        bool ok = await ShellThread.Run(() => FileOps.SetClipboardFiles(paths, cut));
        _pcCut.Clear();
        if (ok && cut) _pcCut.UnionWith(paths);
        FillPcList();
        PcCommandStates();
    }

    private async void PcPaste()
    {
        if (_pc is not { } pc || pc.Path.Length == 0) return;
        string folder = pc.Path;
        List<string>? made = await PcRun(() => FileOps.Paste(Handle, folder));
        _pcCut.Clear();
        if (made is { Count: > 0 }) await PcRefreshAsync(made);
    }

    private async void PcDelete(bool forGood)
    {
        if (!PcCanChange) return;
        List<string> paths = PcPaths();
        Steps.Note(forGood ? "pc delete for good" : "pc delete");
        (bool done, FileOps.Change? deleted) = await PcRun(() =>
        {
            bool ok = FileOps.Delete(Handle, paths, forGood, out FileOps.Change? noted);
            return (ok, noted);
        });
        await PcRefreshAsync(null);
        // The toast's Undo puts back these files, whatever was changed after them.
        if (done && deleted != null) ShowToast(Strings.Get("Deleted"), Strings.Get("Undo"), () => PcUndo(deleted));
    }

    private void PcUndo() => PcUndo(null);

    /// <param name="which">That change, or the last one.</param>
    private async void PcUndo(FileOps.Change? which)
    {
        if (await PcRun(() => FileOps.Journal.Undo(Handle, which))) await PcRefreshAsync(null);
    }

    private async void PcRedo()
    {
        if (await PcRun(() => FileOps.Journal.Redo(Handle))) await PcRefreshAsync(null);
    }

    /// <summary>The folder read again with these items picked, and the first of them in view.</summary>
    private async Task PcRefreshAsync(IEnumerable<string>? pick)
    {
        if (_pc is not { } pc) return;
        PcTab tab = pc.Tab;
        int version = ++pc.Version;
        string path = tab.Path;
        (List<PcEntry>? entries, Dictionary<string, string>? types, _) = await ReadPc(path, pc.Types);
        if (_pc != pc || pc.Version != version || pc.Tab != tab || entries == null) return;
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

    // Renaming in place, as Explorer's: the name without its extension chosen; several picked, they are numbered.

    private void PcBeginRename()
    {
        if (_pc is not { } pc || !PcCanChange) return;
        List<PcEntry> picked = PcPicked();
        int index = pc.Rows.FindIndex(r => r.Entry == picked[0]);
        if (index < 0) return;
        PcScrollTo(index);
        _pcScrollList.UpdateLayout();
        FillPcList();
        PcListRow? slot = _pcPool.FirstOrDefault(s => s.Index == index);
        if (slot?.Name.Parent is not Grid cell) return;
        EndPcRename(save: true);
        _pcRenamePaths = picked.Select(e => e.FullPath).ToList();
        TextBox box = new()
        {
            Text = picked[0].Name,
            FontSize = 14,
            Padding = new Thickness(4, 2, 4, 2),
            Margin = new Thickness(-5, 0, 8, 0),
            MinHeight = 0,
            VerticalAlignment = VerticalAlignment.Center,
            IsSpellCheckEnabled = false,
            Tag = picked[0].FullPath,
        };
        StyleText(box, Colors.Transparent);
        box.Background = new SolidColorBrush(PadColors.NameFill);
        box.BorderBrush = new SolidColorBrush(PadColors.Line(0.6));
        box.BorderThickness = new Thickness(1);
        box.SelectionHighlightColor = new SolidColorBrush(PadColors.TextSelection);
        HideClearButton(box);
        Grid.SetColumn(box, 1);
        cell.Children.Add(box);
        slot.Name.Opacity = 0;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                EndPcRename(save: true);
            }
            else if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                EndPcRename(save: false);
            }
        };
        box.LostFocus += (_, _) =>
        {
            if (_pcRenameBox == box) EndPcRename(save: true);
        };
        _pcRenameBox = box;
        box.Loaded += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            // The name without its extension, as Explorer chooses it; a folder's all.
            int dot = picked[0].IsFolder ? -1 : box.Text.LastIndexOf('.');
            box.Select(0, dot > 0 ? dot : box.Text.Length);
        };
    }

    /// <summary>The rows moved under the name being typed (a scroll): it is kept as typed.</summary>
    private void PcRenameFollow()
    {
        if (_pcRenameBox is not { } box || box.Tag is not string path) return;
        PcListRow? slot = _pcPool.FirstOrDefault(s => s.Name.Parent == box.Parent);
        if (slot?.Entry == null || !SamePath(slot.Entry.FullPath, path)) EndPcRename(save: true);
    }

    private async void EndPcRename(bool save)
    {
        if (_pcRenameBox is not { } box) return;
        _pcRenameBox = null;
        string name = box.Text.Trim();
        (box.Parent as Panel)?.Children.Remove(box);
        foreach (PcListRow s in _pcPool) s.Name.Opacity = 1;
        FillPcList();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, GiveSearchKeyboard);
        List<string> paths = _pcRenamePaths;
        if (!save || name.Length == 0 || paths.Count == 0) return;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            ShowToast(Strings.Get("NameInvalid"));
            return;
        }
        if (paths.Count == 1 && Path.GetFileName(paths[0]) == name) return;
        Steps.Note("pc rename");
        List<string> done = paths.Count == 1
            ? (await PcRun(() => FileOps.Rename(Handle, paths[0], name)) ? new() { Path.Combine(Path.GetDirectoryName(paths[0]) ?? "", name) } : new())
            : (await PcRun(() => FileOps.RenameAll(Handle, paths, name)) ?? new()).Select(p => p.To).ToList();
        if (done.Count > 0) await PcRefreshAsync(done);
    }

    // New items, as Windows' New menu makes them, named in place.

    private async void PcNewMenu(FrameworkElement at)
    {
        if (_pc is not { } pc || pc.Path.Length == 0) return;
        MenuFlyout menu = new();
        foreach (MenuFlyoutItemBase item in await PcNewItems()) menu.Items.Add(item);
        ShowMenu(menu, _stage, at.TransformToVisual(_stage).TransformPoint(new Point(0, at.ActualHeight + 4)));
    }

    private async Task<List<MenuFlyoutItemBase>> PcNewItems()
    {
        List<FileOps.NewKind> kinds = await Task.Run(FileOps.NewKinds);
        Dictionary<string, string> names = await ShellThread.Run(() => kinds.Where(k => !k.IsFolder).ToDictionary(k => k.Extension, k => Icons.TypeName(k.Extension, false), StringComparer.OrdinalIgnoreCase));
        List<MenuFlyoutItemBase> items = new() { Entry("NewFolder", "", () => PcCreate(kinds[0], Strings.Get("NewFolder"))) };
        items.Add(new MenuFlyoutSeparator());
        foreach (FileOps.NewKind kind in kinds.Skip(1).OrderBy(k => names.GetValueOrDefault(k.Extension), StringComparer.CurrentCultureIgnoreCase))
        {
            string type = names.GetValueOrDefault(kind.Extension) ?? kind.Extension;
            MenuFlyoutItem item = new() { Text = type, Icon = PcTypeIcon(kind.Extension) };
            item.Click += (_, _) => PcCreate(kind, string.Format(Strings.Get("NewItem"), type));
            items.Add(item);
        }
        return items;
    }

    private async void PcCreate(FileOps.NewKind kind, string name)
    {
        if (_pc is not { } pc || pc.Path.Length == 0) return;
        string folder = pc.Path;
        Steps.Note("pc new item");
        string? made = await PcRun(() => FileOps.Create(folder, kind, name));
        if (made == null) return;
        await PcRefreshAsync(new[] { made });
        PcBeginRename();
    }

    // The rest of Explorer's commands.

    private async void PcCompress()
    {
        if (_pc is not { } pc || PcPicked() is not { Count: > 0 } picked || picked.Any(e => e.IsDrive)) return;
        List<string> paths = picked.Select(e => e.FullPath).ToList();
        // Beside the first item, as Explorer puts it: a left-pane folder's ZIP went into the folder shown (or nowhere, in
        // This PC), and a search result's too.
        string folder = Path.GetDirectoryName(paths[0].TrimEnd('\\')) is { Length: > 0 } beside ? beside : pc.Path;
        ShowToast(Strings.Get("Working"));
        string? zip = await PcRun(() => FileOps.Compress(paths, folder));
        if (zip == null) return;
        if (_pc == pc && SamePath(folder, pc.Path))
        {
            await PcRefreshAsync(new[] { zip });
            PcBeginRename();
        }
        else if (IsOpen) ShowToast(Strings.Get("Done"));
    }

    private async void PcExtract(string zip)
    {
        ShowToast(Strings.Get("Working"));
        string? folder = await PcRun(() => FileOps.Extract(zip));
        if (folder != null) await PcRefreshAsync(new[] { folder });
    }

    private async void PcShortcut()
    {
        List<string> paths = PcPaths();
        if (paths.Count == 0) return;
        (List<string> made, List<string> refused) = await PcShortcuts(paths, null);
        if (made.Count > 0)
        {
            await PcRefreshAsync(made);
            if (made.Count == 1 && refused.Count == 0) PcBeginRename();
        }
        // A folder that can't be written to (Program Files, Windows): Explorer offers the Desktop instead, and so does this.
        // Before, the error went unsaid and Launchpad started afresh later (a review's finding, 12 Dec 2026).
        if (refused.Count > 0 && IsOpen) ShowToast(Strings.Get("ShortcutNotHere"), Strings.Get("Desktop"), async () =>
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            (List<string> onDesktop, _) = await PcShortcuts(refused, desktop);
            if (IsOpen) ShowToast(Strings.Get(onDesktop.Count > 0 ? "Done" : "CantChange"));
        });
    }

    /// <summary>Shortcuts to the items, beside each or in <paramref name="folder"/>: those made, and the items whose shortcut couldn't be.</summary>
    private static async Task<(List<string> Made, List<string> Refused)> PcShortcuts(List<string> paths, string? folder)
    {
        List<string> made = new(), refused = new();
        foreach (string p in paths)
        {
            try
            {
                made.Add(await ShellThread.Run(() => FileOps.Shortcut(p, folder)));
            }
            catch (Exception e)
            {
                ThisApp.Log($"pc shortcut: {e.GetType().Name} {e.Message}");
                refused.Add(p);
            }
        }
        return (made, refused);
    }

    private void PcCopyAsPath()
    {
        List<string> paths = PcPaths();
        if (paths.Count == 0 && _pc?.Path.Length > 0) paths.Add(_pc.Path);
        if (paths.Count == 0) return;
        DataPackage data = new();
        data.SetText(string.Join("\r\n", paths.Select(p => $"\"{p}\"")));
        Clipboard.SetContent(data);
        ShowToast(Strings.Get("Copied"));
    }

    /// <summary>Copy to… and Move to…: a folder picked in Windows' own dialog, then Windows' own copying.</summary>
    private async void PcCopyMoveTo(bool move)
    {
        List<string> paths = PcPaths();
        if (paths.Count == 0 || move && !PcCanChange) return;
        string? to;
        using (KeepOpen())
        {
            FolderPicker picker = new();
            picker.FileTypeFilter.Add("*");
            using FilePicker.Centred place = new(Handle);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, place.Handle);
            to = (await picker.PickSingleFolderAsync())?.Path;
        }
        // A folder Windows' picker offers that isn't one on the disk (a library) has no path.
        if (string.IsNullOrEmpty(to)) return;
        int done = move
            ? (await PcRun(() => FileOps.Move(Handle, paths, to)))?.Count ?? 0
            : (await PcRun(() => FileOps.Copy(Handle, paths, to)))?.Count ?? 0;
        await PcRefreshAsync(null);
        // Nothing said when cancelled, or when Windows' question was answered with Skip.
        if (done > 0 && IsOpen) ShowToast(Strings.Get(move ? "Moved" : "Copied"));
    }

    /// <summary>
    /// One of Windows' commands, by its own name, run by the helper. One that opens another program's window closes
    /// the Launchpad (Properties, Share, Print…); the others (pins, rotations) leave it open, the folder read again.
    /// </summary>
    private async void PcVerb(string verb, bool closes, string? toast = null)
    {
        if (_pc is not { } pc) return;
        List<string> paths = PcPaths();
        if (paths.Count == 0) return;
        string folder = Path.GetDirectoryName(paths[0].TrimEnd('\\')) is { Length: > 0 } dir ? dir : pc.Path;
        Steps.Note("pc verb " + verb);
        if (closes) Close(returnFocus: false);
        string? said = await ShellCommands.Verb(verb, folder, paths);
        if (closes) return;
        if (said == null) ShowToast(Strings.Get("CantFind"));
        else if (toast != null) ShowToast(Strings.Get(toast));
        await Task.Delay(500);
        await PcRefreshAsync(paths);
    }


    /// <summary>The apps Windows recommends for this kind of file, read for Open with's list.</summary>
    private async Task<List<ShellCommands.Handler>> PcHandlers(PcEntry e) =>
        e.IsFolder ? new() : await ShellThread.Run(() => ShellCommands.Handlers(Path.GetExtension(e.Name)));

    private async void PcOpenWith(ShellCommands.Handler handler, PcEntry first)
    {
        List<string> paths = PcPaths();
        string ext = Path.GetExtension(first.Name);
        Close(returnFocus: false);
        await ShellThread.Run(() => ShellCommands.OpenWith(handler.Name, ext, paths));
    }

    private async void PcSetBackground(string path)
    {
        await ShellThread.Run(() =>
        {
            Wallpaper.Set(path);
            return true;
        });
        ShowToast(Strings.Get("Done"));
    }

    // The menus.

    private static readonly HashSet<string> PictureMenuKinds = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".jfif" };
    private static readonly HashSet<string> ProgramKinds = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".bat", ".cmd", ".msi", ".com" };
    private static readonly HashSet<string> EditKinds = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".bat", ".cmd", ".ps1", ".vbs", ".reg", ".html", ".htm", ".ini", ".log", ".js", ".css" };
    private static readonly HashSet<string> PrintKinds = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".pdf", ".doc", ".docx", ".rtf", ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".xls", ".xlsx", ".ppt", ".pptx" };

    /// <summary>
    /// A right-click anywhere in the list, on a row or below them (Gu, 11 Dec 2026): the menu of what is picked, or with
    /// nothing picked the folder's own menu, as for Explorer's empty space. An item's menu is had by picking it first.
    /// </summary>
    private void PcRightClick(Point where)
    {
        if (_pc is not { } pc) return;
        EndPcRename(save: true);
        if (pc.Tab.Picked.Count > 0 && PcPicked() is [var first, ..]) PcRowMenu(first, where);
        else PcSpaceMenu(where);
    }

    /// <summary>
    /// The menu of what is picked, in Windows 11's shape: Cut, Copy, Rename, Share and Delete as a row of icons, then the
    /// commands that fit it (<paramref name="entry"/>, the first picked, for those that take one), and Show more options
    /// for Windows' complete menu.
    /// </summary>
    /// <param name="nav">A folder of the left pane: its menu acts on it alone, and it can't be cut, renamed, deleted or moved from there.</param>
    private async void PcRowMenu(PcEntry entry, Point where, bool nav = false)
    {
        if (_pc is not { } pc) return;
        EndPcRename(save: true);
        List<PcEntry> picked = nav ? new() { entry } : PcPicked();
        bool one = picked.Count == 1, drives = picked.Any(e => e.IsDrive), folders = picked.All(e => e.IsFolder), files = picked.All(e => !e.IsFolder);
        string ext = one && !entry.IsFolder ? Path.GetExtension(entry.Name) : "";
        List<ShellCommands.Handler> handlers = one && files ? await PcHandlers(entry) : new();
        if (_pc != pc) return;

        CommandBarFlyout menu = new() { AlwaysExpanded = true };
        if (nav)
        {
            _pcMenuTargets = picked;
            // Cleared once a chosen command has read what it acts on: it runs as the menu closes.
            menu.Closed += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => _pcMenuTargets = null);
        }
        void Primary(string glyph, string word, Action run, bool enabled)
        {
            AppBarButton b = new() { Icon = new FontIcon { Glyph = glyph }, Label = Strings.Get(word), IsEnabled = enabled };
            ToolTipService.SetToolTip(b, Strings.Get(word));
            b.Click += (_, _) =>
            {
                menu.Hide();
                run();
            };
            menu.PrimaryCommands.Add(b);
        }
        AppBarButton Secondary(string word, string glyph, Action run, MenuFlyout? sub = null, IconElement? icon = null)
        {
            AppBarButton b = new() { Icon = icon ?? new FontIcon { Glyph = glyph }, Label = Strings.Get(word) };
            if (sub != null) b.Flyout = sub;
            else b.Click += (_, _) =>
            {
                menu.Hide();
                run();
            };
            menu.SecondaryCommands.Add(b);
            return b;
        }
        // Commands Windows has only for some kinds of file (Print, Edit in Notepad): dimmed once Windows' menu, read
        // below, turns out not to have them for these. Chosen anyway, they closed the Launchpad and did nothing.
        List<(AppBarButton Button, string Verb)> windowsOnly = new();
        void Line() => menu.SecondaryCommands.Add(new AppBarSeparator());

        bool canChange = !nav && (!drives && pc.Path.Length > 0 || !drives && pc.Filter.Length > 0);
        Primary("", "Cut", () => PcCopy(cut: true), canChange);
        Primary(Glyphs.Copy, "Copy", () => PcCopy(cut: false), !drives);
        Primary(Glyphs.Rename, "Rename", PcBeginRename, canChange);
        Primary("", "Share", () => PcVerb("Windows.ModernShare", closes: true), files);
        Primary(Glyphs.Delete, "Delete", () => PcDelete(forGood: ShiftDown()), canChange);

        // As Gu chose them from Launchpad's own and Windows' complete menu, all on one page (12 Dec 2026).
        Secondary("Open", Glyphs.Open, () => PcOpen(picked));
        if (folders && one) Secondary("OpenInNewTab", "", () => PcNewTab(entry.FullPath, show: true));
        // The left pane is Gu's own list (12 Dec 2026): a folder is pinned to it, or unpinned, from its menu.
        if (folders && one && !drives)
        {
            bool pinned = PcPins().Any(p => SamePath(p, entry.FullPath));
            Secondary(pinned ? "UnpinFromSidebar" : "PinToSidebar", pinned ? Glyphs.Unpin : Glyphs.Pin, () => PcPin(entry.FullPath, !pinned));
        }
        if (one && files)
        {
            MenuFlyout with = new();
            foreach (ShellCommands.Handler h in handlers)
            {
                MenuFlyoutItem item = new() { Text = h.Shown };
                item.Click += (_, _) => PcOpenWith(h, entry);
                with.Items.Add(item);
            }
            if (handlers.Count > 0) with.Items.Add(new MenuFlyoutSeparator());
            with.Items.Add(Entry("ChooseAnotherApp", null, () => PcVerb("openas", closes: true)));
            Secondary("OpenWith", "", () => { }, with);
        }
        // Programs, scripts and shortcuts (a shortcut's "Run as administrator" is Windows' own).
        if (one && files && (ProgramKinds.Contains(ext) || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))) Secondary("RunAsAdmin", "", () =>
        {
            Apps.Launch("path:" + entry.FullPath, null, admin: true);
            Close(returnFocus: false);
        });
        if (one && ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) Secondary("OpenFileLocation", "", () => PcVerb("opencontaining", closes: true));
        if (one && folders) Secondary("OpenInTerminal", "", () =>
        {
            ShellCommands.Terminal(entry.FullPath);
            Close(returnFocus: false);
        });
        if (pc.Filter.Length > 0 && !nav) Secondary("OpenLocation", "", () =>
        {
            Apps.ShowInFolder(entry.FullPath);
            Close(returnFocus: false);
        });
        if (one && files && NotepadThere) windowsOnly.Add((Secondary("EditInNotepad", "", () => PcVerb(NotepadVerb, closes: true), icon: PcProgramIcon(Path.Combine(Environment.SystemDirectory, "notepad.exe"))), NotepadVerb));
        if (files && picked.All(e => PrintKinds.Contains(Path.GetExtension(e.Name)))) windowsOnly.Add((Secondary("Print", "", () => PcVerb("print", closes: true)), "print"));
        Line();
        if (one && ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) Secondary("ExtractAll", "", () => PcExtract(entry.FullPath));
        if (!drives) Secondary("CompressToZip", "", PcCompress);
        Secondary("CopyAsPath", "", PcCopyAsPath);
        if (!drives)
        {
            Secondary("CopyTo", Glyphs.Copy, () => PcCopyMoveTo(move: false));
            if (canChange) Secondary("MoveTo", "", () => PcCopyMoveTo(move: true));
            if (!nav) Secondary("CreateShortcut", "", PcShortcut);
        }
        // Windows' own submenus, filled from its menu as the helper reads it (about a second): Send to, Cast to
        // Device for pictures, music and video, WinRAR's where it is installed.
        bool sendTo = !drives, cast = files && picked.All(e => CastKinds.Contains(Path.GetExtension(e.Name))), winRar = files && WinRarThere;
        List<(MenuFlyout Sub, Func<ShellCommands.MenuEntry, bool> Is, Func<string, Task<IconElement?>> Icon)> fromWindows = new();
        if (sendTo || cast || winRar) Line();
        if (sendTo) Secondary("SendTo", "\uE724", () => { }, FromWindows(e => e.Kind == "sub-sendto", async name => (await SendToFiles()).TryGetValue(name, out string? file) ? PcProgramIcon(file) : null));
        if (cast) Secondary("CastToDevice", "\uEC15", () => { }, FromWindows(e => e.Kind == "sub" && CastNames.Contains(e.Text), _ => Task.FromResult<IconElement?>(new FontIcon { Glyph = "\uE7F4" })));
        if (winRar) Secondary("WinRAR", "", () => { }, FromWindows(e => e.Kind == "sub" && e.Text.Equals("WinRAR", StringComparison.OrdinalIgnoreCase), _ => Task.FromResult<IconElement?>(PcTypeIcon(".rar"))), icon: PcTypeIcon(".rar"));
        if (one && drives) Secondary("FormatDrive", "\uEDA2", () => PcVerb("format", closes: true));
        Line();
        Secondary("Properties", "", () => PcProperties(picked));
        if (fromWindows.Count > 0 && picked.Count > 0)
        {
            string folder = Path.GetDirectoryName(picked[0].FullPath.TrimEnd('\\')) is { Length: > 0 } dir ? dir : pc.Path;
            ShellCommands.MenuSession? session = ShellCommands.MenuSession.Start(folder, picked.Select(e => e.FullPath).ToList());
            if (session != null)
            {
                menu.Closed += (_, _) => session.Dispose();
                _ = FillFromWindows(session, fromWindows, () => menu.Hide(), entries =>
                {
                    // An empty list means Windows' menu couldn't be read: then nothing is dimmed.
                    if (entries.Count == 0) return;
                    foreach ((AppBarButton button, string verb) in windowsOnly)
                        button.IsEnabled = entries.Any(e => e.Verb.Equals(verb, StringComparison.OrdinalIgnoreCase));
                });
            }
        }
        ShowMenu(menu, _stage, where);

        MenuFlyout FromWindows(Func<ShellCommands.MenuEntry, bool> isIt, Func<string, Task<IconElement?>> iconFor)
        {
            MenuFlyout sub = new();
            sub.Items.Add(new MenuFlyoutItem { Text = Strings.Get("Loading"), IsEnabled = false });
            fromWindows.Add((sub, isIt, iconFor));
            return sub;
        }
    }

    private static readonly HashSet<string> CastKinds = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".jfif", ".heic", ".webp", ".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv" };

    /// <summary>Windows' name for Cast to Device's submenu, in the languages Launchpad speaks.</summary>
    private static readonly HashSet<string> CastNames = new(StringComparer.OrdinalIgnoreCase) { "Cast to Device", "Cast to device", "播放到设备", "投射到设备" };

    /// <summary>Notepad's own "Edit in Notepad" (the Store's Notepad adds it), by its verb.</summary>
    private const string NotepadVerb = "{CA6CC9F1-867A-481E-951E-A28C5E4F01EA}";

    private static bool NotepadThere => Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "Microsoft.WindowsNotepad_8wekyb3d8bbwe"));

    private static bool WinRarThere => KeyThere(@"*\shellex\ContextMenuHandlers\WinRAR") || KeyThere(@"*\shellex\ContextMenuHandlers\WinRAR32");

    private static bool VisualStudioThere => KeyThere(@"Directory\Background\shell\AnyCode");

    /// <summary>Visual Studio's program, from its Open with Visual Studio entry, for its icon.</summary>
    private static string? VisualStudioProgram()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"Directory\Background\shell\AnyCode\command");
            string? command = key?.GetValue(null) as string;
            if (string.IsNullOrEmpty(command)) return null;
            string exe = command.StartsWith('"') ? command[1..command.IndexOf('"', 1)] : command.Split(' ')[0];
            return File.Exists(exe) ? exe : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>What is in the SendTo folder, by the name Windows shows for it, for Send to's icons; read once.</summary>
    private static Dictionary<string, string>? _sendToFiles;

    private static async Task<Dictionary<string, string>> SendToFiles() => _sendToFiles ??= await ShellThread.Run(() =>
    {
        Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string file in Directory.EnumerateFiles(Environment.GetFolderPath(Environment.SpecialFolder.SendTo)))
                if (Icons.DisplayName(file) is { } name) files[name] = file;
        }
        catch (Exception) { }
        return files;
    });

    private static bool KeyThere(string path)
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(path);
            return key != null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Fills the submenus taken from Windows' menu once the helper has read it: each with the entries of the one it is,
    /// or "Not available" when Windows' menu has none such. A pick runs in the helper.
    /// </summary>
    private async Task FillFromWindows(ShellCommands.MenuSession session, List<(MenuFlyout Sub, Func<ShellCommands.MenuEntry, bool> Is, Func<string, Task<IconElement?>> Icon)> wanted, Action hide, Action<List<ShellCommands.MenuEntry>>? read = null)
    {
        List<ShellCommands.MenuEntry> entries = await session.Entries;
        read?.Invoke(entries);
        foreach ((MenuFlyout sub, Func<ShellCommands.MenuEntry, bool> isIt, Func<string, Task<IconElement?>> iconFor) in wanted)
        {
            sub.Items.Clear();
            int at = entries.FindIndex(e => isIt(e));
            if (at >= 0) Add(sub.Items, at + 1, entries[at].Depth + 1);
            if (sub.Items.Count == 0) sub.Items.Add(new MenuFlyoutItem { Text = Strings.Get("NotAvailable"), IsEnabled = false });
            // Each entry's icon, as Windows shows one beside it.
            foreach (MenuFlyoutItem item in sub.Items.OfType<MenuFlyoutItem>().Where(i => i.IsEnabled).ToList())
                if (await iconFor(item.Text) is { } icon) item.Icon = icon;
        }

        // The entries one level below a submenu's, up to the next that isn't deeper.
        void Add(IList<MenuFlyoutItemBase> items, int from, int depth)
        {
            for (int i = from; i < entries.Count && entries[i].Depth >= depth; i++)
            {
                ShellCommands.MenuEntry e = entries[i];
                if (e.Depth > depth) continue;
                if (e.Kind == "line")
                {
                    if (items.Count > 0 && items[^1] is not MenuFlyoutSeparator) items.Add(new MenuFlyoutSeparator());
                }
                else if (e.Kind.StartsWith("sub"))
                {
                    MenuFlyoutSubItem inner = new() { Text = e.Text };
                    Add(inner.Items, i + 1, depth + 1);
                    if (inner.Items.Count > 0) items.Add(inner);
                }
                else if (e.Text.Length > 0)
                {
                    MenuFlyoutItem item = new() { Text = e.Text, IsEnabled = e.Kind == "on" };
                    uint id = e.Id;
                    item.Click += async (_, _) =>
                    {
                        hide();
                        Steps.Note("pc windows menu entry");
                        // The Launchpad stays: a window the entry opens (an archiver's dialog, Bluetooth's) comes in
                        // front and the Launchpad closes as for any other; one that makes a file (a ZIP) leaves it be.
                        if (await session.Pick(id) is { } line && line.StartsWith("error")) ThisApp.Log("windows menu: " + line);
                    };
                    items.Add(item);
                }
            }
            if (items.Count > 0 && items[^1] is MenuFlyoutSeparator) items.RemoveAt(items.Count - 1);
        }
    }

    /// <summary>The empty space's menu: New, Paste, Undo, Redo; Terminal, Explorer, Visual Studio; Copy as path, Properties.</summary>
    private async void PcSpaceMenu(Point where)
    {
        if (_pc is not { } pc) return;
        MenuFlyout menu = new();
        bool here = pc.Path.Length > 0;
        if (here)
        {
            MenuFlyoutSubItem make = new() { Text = Strings.Get("NewMenu"), Icon = new FontIcon { Glyph = Glyphs.Add } };
            foreach (MenuFlyoutItemBase item in await PcNewItems()) make.Items.Add(item);
            menu.Items.Add(make);
            MenuFlyoutItem paste = Entry("Paste", Glyphs.Paste, PcPaste);
            paste.IsEnabled = FileOps.CanPaste;
            menu.Items.Add(paste);
            PcUndoItems(menu);
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        // Sort by, Group by, View and Refresh are the command bar's and the address bar's; Select all and Windows' complete
        // menu went too (Gu, 12 Dec 2026).
        if (here)
        {
            menu.Items.Add(Entry("OpenInTerminal", "", () =>
            {
                ShellCommands.Terminal(pc.Path);
                Close(returnFocus: false);
            }));
        }
        menu.Items.Add(Entry("OpenInExplorer", ExplorerGlyph, () => PcExplorer(pc.Path)));
        if (here && VisualStudioThere)
        {
            MenuFlyoutItem studio = Entry("OpenWithVisualStudio", null, async () =>
            {
                string folder = pc.Path;
                Close(returnFocus: false);
                await ShellCommands.Verb("AnyCode", folder, Array.Empty<string>());
            });
            if (VisualStudioProgram() is { } devenv) studio.Icon = PcProgramIcon(devenv);
            menu.Items.Add(studio);
        }
        if (here)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Entry("CopyAsPath", "", PcCopyAsPath));
            menu.Items.Add(Entry("Properties", "", PcFolderProperties));
        }
        ShowMenu(menu, _stage, where);
    }

    private void PcUndoItems(MenuFlyout menu)
    {
        if (FileOps.Journal.LastDone is { } done) menu.Items.Add(Entry("Undo", Glyphs.Undo, PcUndo));
        if (FileOps.Journal.LastUndone is { } undone) menu.Items.Add(Entry("Redo", "", PcRedo));
    }

    private MenuFlyoutSubItem PcSortItems()
    {
        MenuFlyoutSubItem sort = new() { Text = Strings.Get("SortBy"), Icon = new FontIcon { Glyph = "" } };
        if (_pc is not { } pc) return sort;
        foreach ((PcSort by, string word) in new[] { (PcSort.Name, "Name"), (PcSort.Date, "DateModified"), (PcSort.Created, "DateCreated"), (PcSort.Type, "TypeColumn"), (PcSort.Size, "Size") })
        {
            RadioMenuFlyoutItem item = new() { Text = Strings.Get(word), GroupName = "sort", IsChecked = pc.Tab.By == by };
            item.Click += (_, _) => PcSetSort(by, pc.Tab.By == by ? pc.Tab.Down : by is PcSort.Date or PcSort.Created);
            sort.Items.Add(item);
        }
        sort.Items.Add(new MenuFlyoutSeparator());
        foreach ((bool down, string word) in new[] { (false, "Ascending"), (true, "Descending") })
        {
            RadioMenuFlyoutItem item = new() { Text = Strings.Get(word), GroupName = "direction", IsChecked = pc.Tab.Down == down };
            item.Click += (_, _) => PcSetSort(pc.Tab.By, down);
            sort.Items.Add(item);
        }
        return sort;
    }

    private MenuFlyoutSubItem PcGroupItems()
    {
        MenuFlyoutSubItem group = new() { Text = Strings.Get("GroupBy"), Icon = new FontIcon { Glyph = "" } };
        if (_pc is not { } pc) return group;
        foreach ((PcGroup by, string word) in new[] { (PcGroup.Date, "DateModified"), (PcGroup.Type, "TypeColumn"), (PcGroup.Size, "Size"), (PcGroup.Name, "Name"), (PcGroup.None, "None") })
        {
            RadioMenuFlyoutItem item = new() { Text = Strings.Get(word), GroupName = "group", IsChecked = pc.Tab.GroupBy == by };
            item.Click += (_, _) => PcSetGroup(by);
            group.Items.Add(item);
        }
        return group;
    }

    /// <summary>Explorer's View menu: compact rows, hidden items, extensions, the two panes, the columns.</summary>
    private MenuFlyoutSubItem PcViewItems()
    {
        MenuFlyoutSubItem view = new() { Text = Strings.Get("View"), Icon = new FontIcon { Glyph = "" } };
        foreach (MenuFlyoutItemBase item in PcViewEntries()) view.Items.Add(item);
        return view;
    }

    private List<MenuFlyoutItemBase> PcViewEntries()
    {
        Settings s = _board.Settings;
        List<MenuFlyoutItemBase> items = new()
        {
            Toggle("CompactView", s.PcCompact, v => s.PcCompact = v),
            Toggle("NavigationPane", s.PcNavigation, v => s.PcNavigation = v),
            Toggle("PreviewPane", s.PcPreview, v =>
            {
                s.PcPreview = v;
                if (!v) _pcSizing?.Cancel();
            }),
            new MenuFlyoutSeparator(),
            Toggle("HiddenItems", s.PcHidden, v => s.PcHidden = v, reread: true),
            Toggle("FileNameExtensions", !PcHideKnown, v => s.PcExtensions = v ? "show" : "hide"),
        };
        MenuFlyoutSubItem columns = new() { Text = Strings.Get("Columns") };
        foreach (MenuFlyoutItemBase item in PcColumnEntries()) columns.Items.Add(item);
        items.Add(columns);
        return items;

        ToggleMenuFlyoutItem Toggle(string word, bool on, Action<bool> set, bool reread = false)
        {
            ToggleMenuFlyoutItem item = new() { Text = Strings.Get(word), IsChecked = on };
            item.Click += (_, _) =>
            {
                set(item.IsChecked);
                Store.SaveSettings(s);
                if (reread) PcRefresh();
                else
                {
                    foreach (PcListRow slot in _pcPool) slot.Index = -1;
                    LayoutFolder();
                    PcPreviewSoon();
                }
            };
            return item;
        }
    }

    private List<MenuFlyoutItemBase> PcColumnEntries()
    {
        Settings s = _board.Settings;
        List<MenuFlyoutItemBase> items = new();
        foreach (string key in new[] { "modified", "created", "type", "size", "dimensions", "length" })
        {
            ToggleMenuFlyoutItem item = new() { Text = Strings.Get(PcColumnLooks[key].Word), IsChecked = s.PcColumns.Contains(key) };
            item.Click += (_, _) =>
            {
                if (item.IsChecked && !s.PcColumns.Contains(key)) s.PcColumns.Add(key);
                else if (!item.IsChecked) s.PcColumns.Remove(key);
                Store.SaveSettings(s);
                LayoutFolder();
            };
            items.Add(item);
        }
        return items;
    }

    /// <summary>The column heads' menu: which columns show.</summary>
    private void PcColumnsMenu(Point where)
    {
        MenuFlyout menu = new();
        foreach (MenuFlyoutItemBase item in PcColumnEntries()) menu.Items.Add(item);
        ShowMenu(menu, _stage, where);
    }

    private void PcSortMenu(FrameworkElement at)
    {
        MenuFlyout menu = new();
        MenuFlyoutSubItem sort = PcSortItems();
        foreach (MenuFlyoutItemBase item in sort.Items.ToList())
        {
            sort.Items.Remove(item);
            menu.Items.Add(item);
        }
        ShowMenu(menu, _stage, at.TransformToVisual(_stage).TransformPoint(new Point(0, at.ActualHeight + 4)));
    }

    /// <summary>The command bar's Group by (Gu, 12 Dec 2026: beside Sort by and View, not inside Sort by).</summary>
    private void PcGroupMenu(FrameworkElement at)
    {
        MenuFlyout menu = new();
        MenuFlyoutSubItem group = PcGroupItems();
        foreach (MenuFlyoutItemBase item in group.Items.ToList())
        {
            group.Items.Remove(item);
            menu.Items.Add(item);
        }
        ShowMenu(menu, _stage, at.TransformToVisual(_stage).TransformPoint(new Point(0, at.ActualHeight + 4)));
    }

    /// <summary>A program's or shortcut's own icon, for a menu entry (Notepad's, Visual Studio's, what is in SendTo).</summary>
    private ImageIcon PcProgramIcon(string path)
    {
        ImageIcon icon = new();
        Image probe = new();
        probe.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) => icon.Source = probe.Source);
        _otherIconImages.Add(probe);
        if (_otherIconImages.Count > 200) _otherIconImages.RemoveRange(0, 100);
        lock (_iconsAsked) _otherIconsWanted.Add(path);
        LoadFileIcon(path, Path.GetFileName(path), false, probe, own: true);
        icon.Source = probe.Source;
        return icon;
    }

    /// <summary>Windows' icon for a kind of file, for a menu entry (New, Gu 12 Dec 2026: each had the same plain page).</summary>
    private ImageIcon PcTypeIcon(string ext)
    {
        ImageIcon icon = new();
        // The picture arrives in an image of the window's own, read once per kind and shared (see LoadFileIcon).
        Image probe = new();
        probe.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) => icon.Source = probe.Source);
        _otherIconImages.Add(probe);
        if (_otherIconImages.Count > 200) _otherIconImages.RemoveRange(0, 100);
        string name = "new" + ext.ToLowerInvariant();
        lock (_iconsAsked) _otherIconsWanted.Add(ext.ToLowerInvariant());
        LoadFileIcon(name, name, false, probe);
        icon.Source = probe.Source;
        return icon;
    }

    private void PcViewMenu(FrameworkElement at)
    {
        MenuFlyout menu = new();
        foreach (MenuFlyoutItemBase item in PcViewEntries()) menu.Items.Add(item);
        ShowMenu(menu, _stage, at.TransformToVisual(_stage).TransformPoint(new Point(0, at.ActualHeight + 4)));
    }

    /// <summary>The command bar's "…": picking, tabs, undo, Copy to and Move to, the folder's Properties and Windows' own menu.</summary>
    private void PcMoreMenu(FrameworkElement at)
    {
        if (_pc is not { } pc) return;
        MenuFlyout menu = new();
        menu.Items.Add(Entry("SelectAll", "", () => PcPickAll()));
        menu.Items.Add(Entry("SelectNone", "", PcPickNone));
        menu.Items.Add(Entry("InvertSelection", "", () => PcPickAll(invert: true)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Entry("NewTab", Glyphs.Add, () => PcNewTab("")));
        if (pc.Path.Length > 0) PcUndoItems(menu);
        if (PcCanChange)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Entry("CopyTo", Glyphs.Copy, () => PcCopyMoveTo(move: false)));
            menu.Items.Add(Entry("MoveTo", "", () => PcCopyMoveTo(move: true)));
            menu.Items.Add(Entry("CompressToZip", "", PcCompress));
            menu.Items.Add(Entry("CopyAsPath", "", PcCopyAsPath));
        }
        if (pc.Path.Length > 0)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Entry("OpenInTerminal", "", () =>
            {
                ShellCommands.Terminal(pc.Path);
                Close(returnFocus: false);
            }));
            menu.Items.Add(Entry("Properties", "", PcFolderProperties));
        }
        ShowMenu(menu, _stage, at.TransformToVisual(_stage).TransformPoint(new Point(0, at.ActualHeight + 4)));
    }

    /// <summary>
    /// A left-pane folder's or drive's menu: the same as for that folder in the list (Gu, 12 Dec 2026: a right-click there
    /// went into the folder; it should give its menu).
    /// </summary>
    private void PcNavMenu(string path, string name, Point where)
    {
        bool drive = string.Equals(Path.GetPathRoot(path), path, StringComparison.OrdinalIgnoreCase);
        PcRowMenu(new PcEntry(name, path, IsFolder: true, Modified: default, Size: 0, Free: drive ? 0 : -1), where, nav: true);
    }

    // Explorer's keys.

    /// <summary>The keys while a PC folder is open, as Explorer's. True when used.</summary>
    private bool PcKey(KeyRoutedEventArgs e)
    {
        if (_pc is not { } pc) return false;
        bool ctrl = CtrlDown(), shift = ShiftDown(), alt = e.KeyStatus.IsMenuKeyDown;
        bool typing = _search.Text.Length > 0;
        switch (e.Key)
        {
            case VirtualKey.Up when alt:
                PcUp();
                return true;
            case VirtualKey.Left when alt:
                PcBack();
                return true;
            case VirtualKey.Right when alt:
                PcForward();
                return true;
            case VirtualKey.Up:
            case VirtualKey.Down:
                PcMove(e.Key == VirtualKey.Down ? 1 : -1, shift);
                return true;
            case VirtualKey.PageUp:
            case VirtualKey.PageDown:
                int page = Math.Max(1, (int)(_pcScrollList.ViewportHeight / PcRowH) - 1);
                PcMove(e.Key == VirtualKey.PageDown ? page : -page, shift);
                return true;
            case VirtualKey.Home when !typing:
                PcMove(-pc.Rows.Count, shift);
                return true;
            case VirtualKey.End when !typing:
                PcMove(pc.Rows.Count, shift);
                return true;
            case VirtualKey.Left:
            case VirtualKey.Right:
                return !typing;
            case VirtualKey.Enter when alt:
                // As Explorer's: what is picked, or with nothing picked the folder's own.
                if (PcPicked() is { Count: > 0 } chosen) PcProperties(chosen);
                else PcFolderProperties();
                return true;
            case VirtualKey.Enter when ctrl:
                if (PcPickedOrKeys() is [var one, ..])
                {
                    Apps.ShowInFolder(one.FullPath);
                    Close(returnFocus: false);
                }
                return true;
            case VirtualKey.Enter:
                PcOpen(PcPickedOrKeys());
                return true;
            case VirtualKey.Back when !typing:
                PcBack();
                return true;
            case VirtualKey.Delete when !typing:
                PcDelete(forGood: shift);
                return true;
            case VirtualKey.F2:
                PcBeginRename();
                return true;
            case VirtualKey.F5:
                PcRefresh();
                return true;
            case VirtualKey.F4:
            case VirtualKey.L when ctrl:
            case VirtualKey.D when alt:
                PcEditPath();
                return true;
            case VirtualKey.P when alt:
                PcTogglePreview();
                return true;
            case VirtualKey.Application:
            case VirtualKey.F10 when shift:
                PcKeysMenu();
                return true;
            case VirtualKey.Tab when ctrl:
                PcSwitchTab((pc.TabIndex + (shift ? -1 : 1) + pc.Tabs.Count) % pc.Tabs.Count);
                return true;
            case VirtualKey.T when ctrl:
                PcNewTab("");
                return true;
            case VirtualKey.W when ctrl:
                PcCloseTab(pc.TabIndex);
                return true;
            case VirtualKey.N when ctrl && shift:
                if (PcCanMakeHere) PcCreate(FileOps.Folder, Strings.Get("NewFolder"));
                return true;
            case VirtualKey.C when ctrl && shift:
                PcCopyAsPath();
                return true;
        }
        // With text typed, the text's own keys (Ctrl+A, C, X, V, Z) are the field's.
        if (typing || !ctrl) return false;
        switch (e.Key)
        {
            case VirtualKey.A:
                PcPickAll();
                return true;
            case VirtualKey.C:
                PcCopy(cut: false);
                return true;
            case VirtualKey.X:
                if (PcCanChange) PcCopy(cut: true);
                return true;
            case VirtualKey.V:
                PcPaste();
                return true;
            case VirtualKey.Z:
                PcUndo();
                return true;
            case VirtualKey.Y:
                PcRedo();
                return true;
        }
        return false;
    }

    /// <summary>The menu key, or Shift+F10: the menu of what is picked, beside the keys' row, or the folder's.</summary>
    private void PcKeysMenu()
    {
        if (_pc is not { } pc) return;
        PcListRow? slot = _pcPool.FirstOrDefault(s => s.Index >= 0 && s.Index == pc.Tab.Current && s.Entry != null);
        Point where = slot != null
            ? slot.Row.TransformToVisual(_stage).TransformPoint(new Point(60, slot.Row.ActualHeight))
            : _pcScrollList.TransformToVisual(_stage).TransformPoint(new Point(60, 20));
        _menuFromKeysAt = Environment.TickCount64;
        PcRightClick(where);
    }
}
