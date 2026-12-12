using Launchpad.Model;
using Launchpad.Search;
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

namespace Launchpad.Pad;

/// <summary>Right-click menus, Hide, Show and Remove with Undo, and adding files and folders.</summary>
internal sealed partial class PadWindow
{
    /// <summary>Shows the arrow if the pointer is Windows' "wait" one; any other shape is left alone.</summary>
    private static void ResetWaitCursor()
    {
        CursorInfo info = new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<CursorInfo>() };
        if (GetCursorInfo(ref info) && info.Cursor == LoadCursor(0, 32514)) SetCursor(LoadCursor(0, 32512));
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size, Flags;
        public nint Cursor;
        public int X, Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint LoadCursor(nint instance, nint name);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SetCursor(nint cursor);

    /// <summary>Asks the app to open Settings; the Launchpad closes first.</summary>
    public event Action<string?>? SettingsWanted;

    /// <summary>An icon changed or was added: the app builds it and redraws.</summary>
    public event Action<Item>? IconWanted;

    private static MenuFlyoutItem Entry(string word, string? glyph, Action run)
    {
        MenuFlyoutItem item = new() { Text = Strings.Get(word) };
        if (glyph != null) item.Icon = new FontIcon { Glyph = glyph };
        item.Click += (_, _) => run();
        return item;
    }

    private void ShowMenu(FlyoutBase menu, FrameworkElement at, Point where)
    {
        Steps.Note("menu");
        // Opened with the menu key or Shift+F10: the keyboard goes into it at once, as in Explorer.
        bool fromKeys = Environment.TickCount64 - _menuFromKeysAt < 2000;
        _menuFromKeysAt = long.MinValue / 2;
        if (fromKeys) menu.Opened += (_, _) => AfterFrames(2, () => FocusMenu(last: false));
        // The theme is applied only when it changed: switching it on every menu made WinUI prepare
        // every element in the window again.
        ApplyLook();
        // Drawn inside the Launchpad, which covers the screen anyway, instead of in a window of its own.
        menu.ShouldConstrainToRootBounds = true;
        // Opening a menu leaves Windows' "wait" pointer showing until the mouse moves; it is put back
        // to the arrow as soon as the menu is open, and again in case WinUI sets it a moment later.
        menu.Opened += (_, _) =>
        {
            // A menu in Windows 11's shape (an item's in a PC folder) takes the window's own theme, not the Launchpad's, as
            // MenuFlyout doesn't: its open popups are given the Launchpad's (10 Dec 2026).
            if (menu is CommandBarFlyout)
                foreach (Popup open in VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot))
                    if (open.Child is FrameworkElement shown)
                    {
                        shown.RequestedTheme = _stage.RequestedTheme;
                        if (!AppIcons.Dark) LightMenu(shown);
                    }
            ResetWaitCursor();
            AfterFrames(2, ResetWaitCursor);
            After(300, ResetWaitCursor);
        };
        // The search field keeps the keyboard while a menu is open, so Esc reaches the Launchpad first: it closes
        // the menu (see OnKeyDown). Before, it closed the folder or the Launchpad behind the menu, which stayed.
        _openMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (_openMenu == menu) _openMenu = null;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, GiveSearchKeyboard);
        };
        menu.ShowAt(at, new FlyoutShowOptions { Position = where });
    }

    /// <summary>
    /// A menu in Windows 11's shape draws its row of icons and its list on backdrops of Windows' own, which follow the
    /// window's theme (its content root is always dark, see ApplyLook), not the menu's: in the light theme it showed
    /// black words on dark glass (Gu, 11 Dec 2026: "your right click panel is dark and i can't see anything"). A backdrop
    /// set on the menu itself changed nothing. In the light theme those parts are painted with Windows' own light Acrylic
    /// for menus, and Windows' dark layer over each is hidden.
    /// </summary>
    private static void LightMenu(FrameworkElement shown, int tries = 0)
    {
        // The list's layer comes a frame or two after the menu has opened: looked for again, each frame, until it is there.
        if (!LightMenuParts(shown) && tries < 60) AfterFrames(1, () => LightMenu(shown, tries + 1));
    }

    /// <summary>Paints the parts found; true when each one's backdrop layer was found and hidden.</summary>
    private static bool LightMenuParts(FrameworkElement shown)
    {
        bool all = true;
        Queue<DependencyObject> left = new();
        left.Enqueue(shown);
        while (left.Count > 0)
        {
            DependencyObject node = left.Dequeue();
            if (node is Grid grid && grid.Name.EndsWith("SystemBackdropRoot", StringComparison.Ordinal))
            {
                grid.Background = new AcrylicBrush
                {
                    TintColor = Windows.UI.Color.FromArgb(255, 252, 252, 252),
                    TintOpacity = 0,
                    TintLuminosityOpacity = 0.85,
                    FallbackColor = Windows.UI.Color.FromArgb(255, 249, 249, 249),
                };
                // Windows' backdrop is a layer of its own over the part's background: it goes.
                Microsoft.UI.Composition.Visual? backdrop = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementChildVisual(grid);
                if (backdrop != null) backdrop.IsVisible = false;
                else all = false;
            }
            // The list is in a popup of the menu's own.
            if (node is Popup { Child: { } inner }) left.Enqueue(inner);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) left.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return all;
    }

    /// <summary>The right-click menu showing, if one is.</summary>
    private FlyoutBase? _openMenu;

    /// <summary>When a menu was last asked for with the keyboard (the menu key, Shift+F10): its items take the keyboard as it opens.</summary>
    private long _menuFromKeysAt = long.MinValue / 2;

    /// <summary>Whether the keyboard is in an open menu (one of its items, or its own list in Windows 11's shape).</summary>
    private bool FocusInMenu()
    {
        if (_root.XamlRoot == null || FocusManager.GetFocusedElement(_root.XamlRoot) is not DependencyObject focused) return false;
        HashSet<DependencyObject> menus = new();
        foreach (Popup open in VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot))
            if (open.Child is { } child) menus.Add(child);
        for (DependencyObject? node = focused; node != null; node = VisualTreeHelper.GetParent(node))
            if (menus.Contains(node)) return true;
        return false;
    }

    /// <summary>
    /// The keyboard into the open menu, on its first item or its last: from there the menu moves through its items with
    /// the arrows, opens one with Enter and closes with Esc by itself. For a menu opened while the keyboard stayed
    /// elsewhere (the search field), and for one opened with the menu key or Shift+F10.
    /// </summary>
    private void FocusMenu(bool last)
    {
        if (_root.XamlRoot == null) return;
        List<Control> items = new();
        void Walk(DependencyObject node)
        {
            if (node is UIElement { Visibility: Visibility.Collapsed }) return;
            if (node is Control { IsEnabled: true } c && c is ButtonBase or MenuFlyoutItemBase && c is not MenuFlyoutSeparator) items.Add(c);
            // A menu in Windows 11's shape keeps its list in a popup of its own.
            if (node is Popup { Child: { } inner }) Walk(inner);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        foreach (Popup open in VisualTreeHelper.GetOpenPopupsForXamlRoot(_root.XamlRoot))
            if (open.Child is { } child) Walk(child);
        (last ? items.LastOrDefault() : items.FirstOrDefault())?.Focus(FocusState.Keyboard);
    }

    /// <summary>
    /// An item: Open, Run as admin (apps and .exe files), Open location, Rename, Edit icon, then Hide
    /// (apps found automatically) and Remove. A folder: Open, Rename, Remove folder. An app in the
    /// hidden apps' panel: Open, Show, Remove.
    /// </summary>
    private void ShowItemMenu(Tile tile, Point where)
    {
        if (_drag != null || _board.Get(tile.Id) is not { } item) return;
        MenuFlyout menu = new();
        string typed = _search.Text;
        if (HiddenOpen && _folderTiles.TryGetValue(item.Id, out Tile? inPanel) && inPanel == tile)
        {
            menu.Items.Add(Entry("Open", Glyphs.Open, () => Launch(item, "")));
            menu.Items.Add(Entry("Show", "", () => ShowHidden(item.Id))); // an eye
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Entry("Remove", Glyphs.Delete, () => WithUndo("Removed", () => _board.Remove(item.Id))));
            ShowMenu(menu, tile.Block, where);
            return;
        }
        if (item.Kind == ItemKind.Folder)
        {
            menu.Items.Add(Entry("Open", Glyphs.Open, () => OpenFolder(item.Id)));
            menu.Items.Add(Entry("Rename", Glyphs.Rename, () => RenameFromMenu(tile, item)));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Entry("RemoveFolder", Glyphs.Delete, () => WithUndo("Removed", () => _board.Dissolve(item.Id))));
            ShowMenu(menu, tile.Block, where);
            return;
        }
        menu.Items.Add(Entry("Open", Glyphs.Open, () => Launch(item, typed)));
        if (item.CanRunAsAdmin)
        {
            menu.Items.Add(Entry("RunAsAdmin", "", () =>
            {
                Apps.Launch(item.Id, item.Path, admin: true);
                Usage.Opened(item.Id, typed);
                Seen(item);
                Close(returnFocus: false);
            }));
        }
        if (item.Kind == ItemKind.Dir && item.Path != null) menu.Items.Add(Entry("OpenInExplorer", ExplorerGlyph, () => PcExplorer(item.Path)));
        if (item.Path != null) menu.Items.Add(Entry("OpenLocation", "", () => OpenLocation(item)));
        menu.Items.Add(Entry("Rename", Glyphs.Rename, () => RenameFromMenu(tile, item)));
        menu.Items.Add(Entry("EditIcon", Glyphs.Edit, () => EditIcon(tile, item)));
        menu.Items.Add(new MenuFlyoutSeparator());
        // Hide keeps an app listed with the hidden ones; Remove takes it off the Launchpad for good
        // (the app itself stays installed).
        if (item.IsAutomatic) menu.Items.Add(Entry("Hide", Glyphs.Hide, () => WithUndo("Hidden", () => _board.Hide(item.Id))));
        menu.Items.Add(Entry("Remove", Glyphs.Delete, () => WithUndo("Removed", () => _board.Remove(item.Id))));
        ShowMenu(menu, tile.Block, where);
    }

    private void RenameFromMenu(Tile tile, Item item)
    {
        if (item.Kind == ItemKind.Folder && _openFolder == item.Id)
        {
            BeginRenameFolder();
            return;
        }
        if (_resultsShown)
        {
            _search.Text = "";
            ShowResults(false);
        }
        DispatcherQueue.Post(() =>
        {
            if (BringIntoView(item.Id) is { } shown) BeginRenameTile(shown);
        });
    }

    /// <summary>
    /// Shows an item where it is kept, its folder opened or its page in view, and returns its tile
    /// there. Renaming a search result put the name box on its page even when that wasn't the one in
    /// view: typing went into a box nobody could see (a review's finding, 26 Nov 2026).
    /// </summary>
    private Tile? BringIntoView(string id)
    {
        if (!IsOpen || _closing) return null;
        if (_openFolder != null && _folderTiles.TryGetValue(id, out Tile? inPanel)) return inPanel;
        if (_board.FolderOf(id) is { } folder)
        {
            // Its own page first, so the panel grows out of the folder's icon.
            JumpToPage(_board.Find(folder).Page);
            OpenFolder(folder);
            int at = FolderSlots().FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
            TurnFolderPage(at / FolderPerPage);
            return _folderTiles.GetValueOrDefault(id);
        }
        int page = _board.Find(id).Page;
        if (page < 0) return null;
        if (_openFolder != null) CloseFolder();
        JumpToPage(page);
        return _tiles.GetValueOrDefault(id);
    }

    /// <summary>Empty space: Add file, Add folder, New folder, Hidden (when something is), Settings.</summary>
    private void ShowSpaceMenu(Point where)
    {
        if (_drag != null) return;
        MenuFlyout menu = new();
        menu.Items.Add(Entry("AddFile", "", () => _ = AddAsync(folder: false)));
        menu.Items.Add(Entry("AddFolder", "", () => _ = AddAsync(folder: true)));
        menu.Items.Add(Entry("NewFolder", "", () =>
        {
            if (_openFolder != null) CloseFolder(animate: false);
            string id = _board.NewFolder(_page);
            _board.Save();
            PlaceTiles(animate: true);
            (int page, _) = _board.Find(id);
            GoToPage(page);
            OpenFolder(id, rename: true);
        }));
        menu.Items.Add(new MenuFlyoutSeparator());
        if (_board.HiddenCount > 0) menu.Items.Add(Entry("Hidden", Glyphs.Hide, () => OpenFolder(HiddenPanel)));
        menu.Items.Add(Entry("Settings", Glyphs.Settings, () => OpenSettings(null)));
        // On the stage (the same size and place as the root), so the menu takes the Launchpad's theme.
        ShowMenu(menu, _stage, where);
    }

    /// <summary>A This PC row: Open, Open location, Copy path, Add to Launchpad.</summary>
    private void ShowPcMenu(Ranked r, FrameworkElement row, Point where, Action open, Action location)
    {
        MenuFlyout menu = new();
        string path = r.Hit.FullPath;
        menu.Items.Add(Entry("Open", Glyphs.Open, open));
        menu.Items.Add(Entry("OpenLocation", "", location));
        menu.Items.Add(Entry("CopyPath", Glyphs.Copy, () =>
        {
            DataPackage data = new();
            data.SetText(path);
            Clipboard.SetContent(data);
            ShowToast(Strings.Get("Copied"));
        }));
        menu.Items.Add(Entry("AddToLaunchpad", Glyphs.Add, () => AddPath(path)));
        ShowMenu(menu, row, where);
    }

    public void OpenSettings(string? page)
    {
        Close(animate: false, returnFocus: false);
        SettingsWanted?.Invoke(page);
    }

    /// <summary>A hidden app shown again, at the end of the last page; the panel closes once none are left.</summary>
    private void ShowHidden(string id) => WithUndo("Shown", () => _board.Unhide(id));

    /// <summary>
    /// Hide, Show and Remove show a toast with Undo for about 6 seconds. Undo puts back the whole layout as it was, so it
    /// does so only while nothing else has changed it since: a folder made or an icon moved in those seconds, or an app
    /// installed, was undone with it, unseen (a review's finding, 13 Dec 2026).
    /// </summary>
    private void WithUndo(string word, Action change)
    {
        Steps.Note("change with Undo: " + word);
        string before = _board.Snapshot();
        change();
        string after = _board.Snapshot();
        _board.Save();
        PlaceTiles(animate: true);
        if (_openFolder != null && PanelData(_openFolder) == null) CloseFolder();
        else if (_openFolder != null) LayoutFolder(animate: true);
        if (_resultsShown) ShowLocal(_search.Text);
        ShowToast(Strings.Get(word), Strings.Get("Undo"), () =>
        {
            if (_board.Snapshot() != after)
            {
                ShowToast(Strings.Get("CantUndo"));
                return;
            }
            HashSet<string> had = new(_board.Items.Keys, StringComparer.OrdinalIgnoreCase);
            _board.Restore(before);
            _board.Save();
            PlaceTiles(animate: true);
            if (_openFolder != null) LayoutFolder(animate: true);
            // A removed file, folder or link is made again, without its icon: it came back as an empty
            // plate (a review's finding, 26 Nov 2026). The icon is still kept, so it shows at once.
            foreach (Item again in _board.Items.Values.Where(i => !had.Contains(i.Id) && i.ShellName != null).ToList()) IconWanted?.Invoke(again);
        });
    }

    /// <summary>Add file and Add folder open Windows' picker on top of the Launchpad.</summary>
    private async Task AddAsync(bool folder)
    {
        using IDisposable keep = KeepOpen();
        try
        {
            string? path;
            if (folder)
            {
                FolderPicker picker = new();
                picker.FileTypeFilter.Add("*");
                // In the middle of the screen, not its corner (see FilePicker.Centred).
                using FilePicker.Centred place = new(Handle);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, place.Handle);
                StorageFolder? chosen = await picker.PickSingleFolderAsync();
                path = chosen?.Path;
            }
            // Windows' own dialog, which hands back a chosen shortcut itself rather than what it points to.
            else path = FilePicker.PickFile(Handle);
            if (path != null) AddPath(path);
        }
        catch (Exception e)
        {
            ThisApp.Log($"add: {e}");
        }
    }

    /// <summary>Keeps a file or folder in the Launchpad, at the end of the last page, and shows where it went.</summary>
    public void AddPath(string path)
    {
        string id = _board.Add(path);
        _board.Save();
        if (_resultsShown)
        {
            _search.Text = "";
            ShowResults(false);
        }
        PlaceTiles(animate: true);
        // Already there, in a folder: the folder opens on its page, with it chosen. Nothing showed before (4 Dec 2026).
        if (_board.FolderOf(id) != null)
        {
            DispatcherQueue.Post(() =>
            {
                if (BringIntoView(id) != null) SelectTile(id);
            });
            return;
        }
        (int page, _) = _board.Find(id);
        if (page >= 0) GoToPage(page);
        if (_board.Get(id) is { } item)
        {
            IconWanted?.Invoke(item);
            SelectTile(id);
        }
    }

    /// <summary>
    /// A file or folder from Explorer's Add to Launchpad or dropped from Explorer. Open, it shows
    /// where it went; closed, it joins the end quietly and is there next time.
    /// </summary>
    public void AddFromOutside(string path, int page = -1, int index = -1)
    {
        if (IsOpen && page < 0)
        {
            AddPath(path);
            return;
        }
        string id = _board.Add(path);
        if (page >= 0)
        {
            _board.Lift(id);
            _board.Insert(page, index, id);
        }
        _board.Save();
        PlaceTiles(animate: IsOpen);
        if (_board.Get(id) is { } item) IconWanted?.Invoke(item);
    }
}
