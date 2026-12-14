using System.Text.Json;
using Launchpad.Search;

namespace Launchpad.Model;

public enum ItemKind
{
    App,
    File,
    Dir,
    Url,
    Folder,
}

/// <summary>One thing on the grid or in a folder.</summary>
public sealed class Item
{
    public required string Id { get; init; }
    public ItemKind Kind { get; init; }
    /// <summary>The name from Windows or the file, before any rename.</summary>
    public string BaseName { get; set; } = "";
    public string Name { get; set; } = "";
    public NameKey Key { get; set; } = new();
    /// <summary>The name <see cref="Key"/> was made from: an unchanged name keeps its key.</summary>
    internal string? KeyFor { get; set; }
    internal AppEntry? App { get; set; }
    /// <summary>The names it is found by besides its own (see <see cref="OtherNames"/>).</summary>
    internal OtherNames.Extra? Extra { get; set; }
    /// <summary>The file or folder itself: for an app, its .exe when it is a classic app.</summary>
    public string? Path { get; set; }
    /// <summary>An app that has been uninstalled, or a file that has gone: it keeps its place at 40% until removed.</summary>
    public bool Missing { get; set; }
    public IconInfo? Icon { get; set; }

    public bool IsStoreApp => App?.IsStore == true;

    /// <summary>Classic apps, Store apps Windows offers it for (Terminal, Notepad: see AppEntry.Admin), .exe files and shortcuts can run as administrator.</summary>
    public bool CanRunAsAdmin => Kind == ItemKind.App ? !IsStoreApp || App?.Admin == true
        : Kind == ItemKind.File && Path != null && (Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase));

    /// <summary>Found automatically, so it is hidden rather than removed.</summary>
    public bool IsAutomatic => Kind == ItemKind.App;

    /// <summary>What the shell parses to find this item's icon.</summary>
    public string? ShellName => Kind switch
    {
        ItemKind.App => "shell:AppsFolder\\" + Id[4..],
        ItemKind.File or ItemKind.Dir => Path,
        _ => null,
    };
}

/// <summary>
/// Everything the Launchpad shows and where it sits. Pages fill in order with no gaps; an item
/// pushed off a full page goes to the start of the next, and an empty page disappears. When an item
/// leaves its page (dragged elsewhere or into a folder, hidden, removed, gone from Windows), an empty
/// folder is removed or a larger grid makes room, the items after it move forward across the pages
/// that were full; a page that had room keeps it.
/// </summary>
internal sealed class Board
{
    public LayoutData Layout { get; private set; } = new();
    public Settings Settings { get; }
    public Dictionary<string, Item> Items { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The layout or items changed: the grid redraws.</summary>
    public event Action? Changed;

    public Board(Settings settings)
    {
        Settings = settings;
    }

    public (int Columns, int Rows) Grid => Layout.Grid switch
    {
        "roomy" => (6, 4),
        "dense" => (8, 6),
        _ => (7, 5),
    };

    public int Capacity => Grid.Columns * Grid.Rows;

    public Item? Get(string id) => Items.GetValueOrDefault(id);

    public FolderData? Folder(string id) => Layout.Folders.GetValueOrDefault(id);

    /// <summary>
    /// Loads the layout and brings in the apps Windows has now. Installed apps not yet placed join
    /// the end; the first time, every app goes in A to Z, Chinese names in pinyin order.
    /// </summary>
    public void Load(LayoutData? saved, List<AppEntry> apps)
    {
        bool first = saved == null;
        Layout = saved ?? new LayoutData();
        RepairAndLog();
        Merge(apps, first);
    }

    /// <summary>The layout format this build writes; <see cref="Repair"/> brings an older one up to it.</summary>
    public const int LayoutVersion = 1;

    /// <summary>
    /// Puts right what a layout read from a file can have wrong (2 Dec 2026): Import, Restore and a damaged
    /// layout.json used to be taken as they were, checked only for having pages. An item shown twice, a
    /// folder inside a folder, a page naming a folder that doesn't exist, a folder on no page, an id of no
    /// known kind, and empty entries could each leave a gap, a tile that couldn't be clicked or an error
    /// later. Each item stays where it is first found, reading the pages in order, a folder's items where
    /// the folder is, then the hidden apps. A folder on no page goes to the end, with what it holds.
    /// Empty and one-item folders stay: New folder makes them. What was put right goes to error.log.
    /// </summary>
    public static List<string> Repair(LayoutData layout)
    {
        List<string> fixes = new();
        void Note(int count, string what)
        {
            if (count > 0) fixes.Add($"{count} {what}");
        }
        layout.Pages ??= new();
        layout.Folders ??= new();
        layout.Hidden ??= new();
        layout.Removed ??= new();
        layout.Custom ??= new();
        layout.Gone ??= new();
        layout.New ??= new();
        if (layout.Grid is not ("roomy" or "standard" or "dense"))
        {
            fixes.Add($"grid \"{layout.Grid}\"");
            layout.Grid = "standard";
        }
        if (layout.Version > LayoutVersion) fixes.Add($"written by a newer Launchpad (format {layout.Version}), read as format {LayoutVersion}");
        // Older formats would be brought up to date here, one step at a time.
        layout.Version = LayoutVersion;

        int pagesGone = layout.Pages.RemoveAll(page => page == null);
        int notFolders = 0;
        foreach (string key in layout.Folders.Keys.ToList())
        {
            if (!key.StartsWith("folder:", StringComparison.Ordinal) || layout.Folders[key] is not { } folder)
            {
                layout.Folders.Remove(key);
                notFolders++;
                continue;
            }
            folder.Name ??= PersonalApps.Strings.Get("Folder");
            folder.Items ??= new();
        }

        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        int unknown = 0, repeated = 0, noSuchFolder = 0, nested = 0, onNoPage = 0;
        static bool Known(string? id) => id != null && (id.StartsWith("app:", StringComparison.Ordinal) || id.StartsWith("path:", StringComparison.Ordinal)
            || id.StartsWith("url:", StringComparison.Ordinal) || id.StartsWith("folder:", StringComparison.Ordinal));
        static bool IsFolder(string id) => id.StartsWith("folder:", StringComparison.Ordinal);

        // A folder's items: once each, and no folders.
        void CleanFolder(FolderData folder)
        {
            for (int i = 0; i < folder.Items.Count; i++)
            {
                string? id = folder.Items[i];
                if (!Known(id)) unknown++;
                else if (IsFolder(id!)) nested++;
                else if (!seen.Add(id!)) repeated++;
                else continue;
                folder.Items.RemoveAt(i--);
            }
        }

        foreach (List<string> page in layout.Pages)
        {
            for (int i = 0; i < page.Count; i++)
            {
                string? id = page[i];
                if (!Known(id)) unknown++;
                else if (IsFolder(id!) && !layout.Folders.ContainsKey(id!)) noSuchFolder++;
                else if (!seen.Add(id!)) repeated++;
                else
                {
                    if (IsFolder(id!)) CleanFolder(layout.Folders[id!]);
                    continue;
                }
                page.RemoveAt(i--);
            }
        }
        // Folders no page shows: at the end, unless nothing of theirs is left to show.
        foreach ((string id, FolderData folder) in layout.Folders.ToList())
        {
            if (seen.Contains(id)) continue;
            int had = folder.Items.Count;
            CleanFolder(folder);
            onNoPage++;
            if (had > 0 && folder.Items.Count == 0)
            {
                layout.Folders.Remove(id);
                continue;
            }
            seen.Add(id);
            if (layout.Pages.Count == 0) layout.Pages.Add(new List<string>());
            layout.Pages[^1].Add(id);
        }
        // Hidden: apps only, and not one that is also placed.
        for (int i = 0; i < layout.Hidden.Count; i++)
        {
            string? id = layout.Hidden[i];
            if (id == null || !id.StartsWith("app:", StringComparison.Ordinal)) unknown++;
            else if (!seen.Add(id)) repeated++;
            else continue;
            layout.Hidden.RemoveAt(i--);
        }
        // Once each, in the same lists (what holds a list keeps holding it).
        int lists = 0;
        foreach (List<string> list in new[] { layout.Removed, layout.New })
        {
            HashSet<string> once = new(StringComparer.OrdinalIgnoreCase);
            lists += list.RemoveAll(id => id == null || !once.Add(id));
        }
        foreach (string key in layout.Custom.Where(pair => pair.Value == null).Select(pair => pair.Key).ToList()) layout.Custom.Remove(key);
        foreach (string key in layout.Gone.Where(pair => pair.Value == null).Select(pair => pair.Key).ToList()) layout.Gone.Remove(key);

        Note(unknown, "ids of no known kind");
        Note(repeated, "items shown more than once");
        Note(noSuchFolder, "pages naming a folder that doesn't exist");
        Note(nested, "folders inside folders");
        Note(onNoPage, "folders on no page");
        Note(notFolders, "folders that aren't");
        Note(pagesGone + lists, "empty entries");
        return fixes;
    }

    /// <summary>Repairs the layout just put in place, and says so in error.log if anything was wrong.</summary>
    private void RepairAndLog()
    {
        List<string> fixes = Repair(Layout);
        if (fixes.Count > 0) PersonalApps.ThisApp.Log($"layout repaired: {string.Join(", ", fixes)}");
    }

    /// <summary>When each app Windows no longer has was first found gone (Environment.TickCount64).</summary>
    private readonly Dictionary<string, long> _goneSince = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How long an app must stay gone before it leaves the Launchpad: an update that takes it away for a moment keeps its place.</summary>
    public static readonly TimeSpan GoneFor = TimeSpan.FromSeconds(60);

    /// <summary>Apps are gone but not yet for <see cref="GoneFor"/>: the Apps folder should be read again after that.</summary>
    public bool GonePending => _goneSince.Count > 0;

    /// <summary>The last read listed fewer than half the apps the Launchpad has: nothing faded or left, and the Apps folder should be read again soon.</summary>
    public bool ShortRead { get; private set; }

    /// <summary>
    /// The Apps folder changed: new apps join the end of the last page. An app Windows no longer has
    /// fades to 40% and, once it has been gone for a minute, leaves the Launchpad (Gu's choice, 23 Nov
    /// 2026). When Windows has it again within 30 days, it goes back where it was with its own name and
    /// look (1 Dec 2026): PowerToys' updates take over a minute, and it came back at the end each time.
    /// </summary>
    public void Merge(List<AppEntry> apps, bool sortAll = false, bool markNew = true)
    {
        string before = Look();
        // An app Windows lists twice is one app.
        apps = apps.DistinctBy(a => a.Id, StringComparer.OrdinalIgnoreCase).ToList();
        HashSet<string> present = new(apps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
        // A read listing fewer than half the apps the Launchpad has (none, if the shell failed; part, just
        // after signing in) says nothing about the others: they keep their look, and the app reads again
        // soon (see ShortRead). Before 4 Dec 2026 they faded and said "Not installed" until the next read.
        int knownApps = AllPlacedIds().Concat(Layout.Hidden).Count(id => id.StartsWith("app:", StringComparison.Ordinal));
        ShortRead = present.Count * 2 < knownApps;
        // Where the apps are installed, for This PC's search (see Places); a short read keeps the folders known before.
        if (!ShortRead && apps.Count > 0) Places.SetApps(apps);
        foreach (AppEntry app in apps)
        {
            if (!Items.TryGetValue(app.Id, out Item? item))
            {
                item = new Item { Id = app.Id, Kind = ItemKind.App };
                Items[app.Id] = item;
            }
            item.App = app;
            item.BaseName = app.Name;
            item.Path = app.File;
            item.Missing = false;
        }
        // Everything the layout places or hides gets an item, even if Windows no longer has it.
        foreach (string id in AllPlacedIds().Concat(Layout.Hidden).ToList())
        {
            if (Items.TryGetValue(id, out Item? known))
            {
                if (known.Kind == ItemKind.App && !ShortRead) known.Missing = !present.Contains(id);
                continue;
            }
            Item? made = Make(id);
            if (made == null) continue;
            if (made.Kind == ItemKind.App && ShortRead) made.Missing = false;
            Items[id] = made;
        }
        // An app that is back has its own name and look again.
        foreach (string id in present)
            if (Layout.Gone.TryGetValue(id, out GonePlace? place) && place.Custom != null) Layout.Custom.TryAdd(id, place.Custom);
        foreach (Item item in Items.Values) Rename(item);
        ForgetGone(present);

        // Placed, hidden and removed apps all stay where they are: only apps new to the Launchpad join.
        HashSet<string> settled = new(AllPlacedIds().Concat(Layout.Hidden).Concat(Layout.Removed), StringComparer.OrdinalIgnoreCase);
        List<Item> fresh = apps.Select(a => Items[a.Id]).Where(i => !settled.Contains(i.Id)).ToList();
        if (sortAll) fresh = fresh.OrderBy(i => i.Key.SortKey, StringComparer.Ordinal).ToList();
        // Those that were here before go back first, in their order.
        foreach (Item item in fresh.OrderBy(i => Layout.Gone.TryGetValue(i.Id, out GonePlace? g) ? g.Page * 1000 + g.Index : int.MaxValue).ToList())
        {
            if (PutBack(item.Id)) continue;
            Append(item.Id);
            // Not on the first start or after Reset, when every app is placed at once.
            // Nor after an Import or a restored backup: apps the file didn't name aren't new to the user.
            if (!sortAll && markNew && !IsNew(item.Id)) Layout.New.Add(item.Id);
        }
        Normalize();
        DoneNaming();
        // A read that found nothing new (most of them) leaves the grid as it is.
        if (Look() != before) Changed?.Invoke();
    }

    /// <summary>The files and folders added to the Launchpad, for <see cref="RefreshPaths"/>.</summary>
    public List<string> AddedPaths() =>
        Items.Values.Where(i => i.Kind is ItemKind.File or ItemKind.Dir && i.Path != null).Select(i => i.Path!).ToList();

    /// <summary>For each path: true for a folder, false for a file, null when it is gone (or can't be reached). Off the window thread: a drive that isn't there can take a while.</summary>
    public static Dictionary<string, bool?> PathFacts(IEnumerable<string> paths)
    {
        Dictionary<string, bool?> facts = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            try
            {
                facts[path] = Directory.Exists(path) ? true : File.Exists(path) ? false : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return facts;
    }

    /// <summary>
    /// Files and folders added to the Launchpad, faded when gone and back to full when they return, a
    /// folder that returns as one again: they were checked only when Launchpad started (a review's
    /// finding, 26 Nov 2026). They keep their place and look either way. Returns the items that came back.
    /// </summary>
    public List<Item> RefreshPaths(IReadOnlyDictionary<string, bool?> facts)
    {
        List<Item> back = new();
        bool changed = false;
        foreach (Item item in Items.Values.Where(i => i.Kind is ItemKind.File or ItemKind.Dir && i.Path != null).ToList())
        {
            if (!facts.TryGetValue(item.Path!, out bool? dir)) continue;
            if (dir == null)
            {
                if (item.Missing) continue;
                item.Missing = true;
                changed = true;
            }
            else if (dir == (item.Kind == ItemKind.Dir))
            {
                if (!item.Missing) continue;
                item.Missing = false;
                back.Add(item);
                changed = true;
            }
            else
            {
                // Gone as a file and back as a folder (or the other way): an item of the right kind, with no icon until one is built.
                Item again = new() { Id = item.Id, Kind = dir == true ? ItemKind.Dir : ItemKind.File, Path = item.Path, BaseName = item.BaseName };
                Items[item.Id] = again;
                Rename(again);
                back.Add(again);
                changed = true;
            }
        }
        if (changed) Changed?.Invoke();
        return back;
    }

    /// <summary>Everything a read of the Apps folder can change that shows: the layout, and each item's name, path and whether it is gone.</summary>
    private string Look()
    {
        System.Text.StringBuilder look = new(Snapshot());
        foreach (Item item in Items.Values.OrderBy(i => i.Id, StringComparer.Ordinal))
            look.Append('\n').Append(item.Id).Append('|').Append(item.Name).Append('|').Append(item.Path).Append('|').Append(item.Missing);
        return look.ToString();
    }

    /// <summary>A file or folder was made without looking at the disk (see <see cref="Make"/>): RefreshPaths should look soon.</summary>
    public bool Guessed { get; private set; }

    /// <param name="look">Look at the disk wherever the path is: a file or folder the user has just chosen, so its drive answers.</param>
    private Item? Make(string id, bool look = false)
    {
        if (id.StartsWith("app:")) return new Item { Id = id, Kind = ItemKind.App, BaseName = id[4..], Missing = true };
        if (id.StartsWith("path:"))
        {
            string path = id[5..];
            bool dir, missing;
            // On this PC's own drives the disk answers at once. A network share, a USB drive or a disc that isn't there can
            // keep the window thread waiting many seconds for each item, at every start (a review's finding, 13 Dec 2026):
            // there the kind is taken from the name, and RefreshPaths, which looks off the window thread, puts it right.
            if (look || QuickToLookAt(path))
            {
                dir = Directory.Exists(path);
                missing = !dir && !File.Exists(path);
            }
            else
            {
                dir = path.EndsWith('\\') || System.IO.Path.GetExtension(path).Length == 0;
                missing = false;
                Guessed = true;
            }
            return new Item
            {
                Id = id,
                Kind = dir ? ItemKind.Dir : ItemKind.File,
                Path = path,
                BaseName = ShownFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path,
                Missing = missing,
            };
        }
        if (id.StartsWith("url:"))
        {
            string url = id[4..];
            string name = Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : url;
            return new Item { Id = id, Kind = ItemKind.Url, BaseName = name };
        }
        if (id.StartsWith("folder:")) return new Item { Id = id, Kind = ItemKind.Folder };
        return null;
    }

    /// <summary>
    /// Whether a path is on one of this PC's own fixed drives, where looking at it takes no time; not a network share,
    /// a removable drive or a disc. Asking the drive's kind doesn't wait for the drive itself.
    /// </summary>
    internal static bool QuickToLookAt(string path)
    {
        if (path.Length < 3 || path[1] != ':' || path[2] != '\\') return false;
        try
        {
            return new DriveInfo(path[..1]).DriveType == DriveType.Fixed;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>A file's name as Explorer shows it, for shortcuts too: "启动 Jupyter", not "启动 Jupyter.lnk".</summary>
    private static string ShownFileName(string path)
    {
        string ext = System.IO.Path.GetExtension(path);
        return ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase)
            ? System.IO.Path.GetFileNameWithoutExtension(path)
            : System.IO.Path.GetFileName(path);
    }

    /// <summary>
    /// Takes apps off that have been gone for <see cref="GoneFor"/>, closing up the pages as Remove
    /// does. Nothing goes when Windows listed fewer than half the apps the Launchpad knows, as the
    /// Apps folder can be half read just after signing in.
    /// </summary>
    private void ForgetGone(HashSet<string> present)
    {
        List<string> placed = AllPlacedIds().Concat(Layout.Hidden).Where(id => id.StartsWith("app:")).ToList();
        foreach (string id in _goneSince.Keys.ToList())
        {
            if (present.Contains(id) || !placed.Contains(id, StringComparer.OrdinalIgnoreCase)) _goneSince.Remove(id);
        }
        long month = DateTimeOffset.Now.AddDays(-30).ToUnixTimeMilliseconds();
        foreach (string id in Layout.Gone.Keys.ToList())
        {
            if (Layout.Gone[id].Time < month || placed.Contains(id, StringComparer.OrdinalIgnoreCase)) Layout.Gone.Remove(id);
        }
        if (present.Count * 2 < placed.Count) return;
        long now = Environment.TickCount64;
        List<string> leaving = new();
        foreach (string id in placed)
        {
            if (present.Contains(id)) continue;
            if (!_goneSince.TryGetValue(id, out long since)) _goneSince[id] = now;
            else if (now - since >= GoneFor.TotalMilliseconds) leaving.Add(id);
        }
        if (leaving.Count == 0) return;
        bool[] full = FullPages(Capacity);
        HashSet<string> all = new(leaving, StringComparer.OrdinalIgnoreCase);
        foreach (string id in leaving) Layout.Gone[id] = PlaceOf(id, all);
        foreach (string id in leaving)
        {
            Take(id);
            Layout.Custom.Remove(id);
            Opened(id);
            Items.Remove(id);
            _goneSince.Remove(id);
            PersonalApps.ThisApp.Log($"gone from Windows for a minute, taken off: {id}");
        }
        CloseUp(full);
    }

    /// <summary>Where an app is, described by what stays around it: the pages close up behind it.</summary>
    private GonePlace PlaceOf(string id, HashSet<string> leaving)
    {
        GonePlace place = new()
        {
            Time = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
            Custom = Layout.Custom.GetValueOrDefault(id),
            Hidden = Layout.Hidden.Contains(id, StringComparer.OrdinalIgnoreCase),
        };
        string onPage = id;
        if (FolderOf(id) is { } folderId)
        {
            FolderData folder = Layout.Folders[folderId];
            onPage = folderId;
            place.Folder = folderId;
            place.FolderName = folder.Name;
            place.FolderIndex = folder.Items.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
            place.Partner = folder.Items.Where(x => !string.Equals(x, id, StringComparison.OrdinalIgnoreCase)).OrderBy(leaving.Contains).FirstOrDefault();
            place.Remake = folder.Items.Count(x => !leaving.Contains(x)) < 2;
        }
        (place.Page, place.Index) = Find(onPage);
        if (place.Page >= 0)
        {
            List<string> page = Layout.Pages[place.Page];
            place.Prev = UpToStaying(page.Take(place.Index).Reverse());
            place.Next = UpToStaying(page.Skip(place.Index + 1));
        }
        return place;

        List<string> UpToStaying(IEnumerable<string> away)
        {
            List<string> near = new();
            foreach (string x in away)
            {
                near.Add(x);
                if (!leaving.Contains(x)) break;
            }
            return near;
        }
    }

    /// <summary>
    /// An app that is back goes where it was: hidden, into its folder (made again if it gave way), or
    /// between its neighbours. False when it wasn't here before, or nothing of its place is left.
    /// </summary>
    private bool PutBack(string id)
    {
        if (!Layout.Gone.Remove(id, out GonePlace? place)) return false;
        PersonalApps.ThisApp.Log($"back where it was: {id}");
        if (place.Hidden)
        {
            Layout.Hidden.Add(id);
            return true;
        }
        if (place.Folder != null)
        {
            // The same folder: its number may have gone to another one since.
            if (Folder(place.Folder) is { } folder
                && (folder.Name == place.FolderName || (place.Partner != null && folder.Items.Contains(place.Partner, StringComparer.OrdinalIgnoreCase))))
            {
                folder.Items.Insert(Math.Clamp(place.FolderIndex, 0, folder.Items.Count), id);
                return true;
            }
            if (place.Remake && place.Partner != null && Find(place.Partner).Page >= 0 && Combine(place.Partner, id) is { } made)
            {
                FolderData again = Layout.Folders[made];
                again.Name = place.FolderName ?? again.Name;
                if (place.FolderIndex == 0) again.Items.Reverse();
                Rename(Items[made]);
                return true;
            }
        }
        // Nearest first: a neighbour that left with it may be back already.
        (int Page, int Index) Nearest(List<string> ids) => ids.Select(Find).Where(f => f.Page >= 0).DefaultIfEmpty((-1, -1)).First();
        (int Page, int Index) before = Nearest(place.Prev), after = Nearest(place.Next);
        // Between its neighbours; if they were moved apart since, beside the one still on its page.
        if (before.Page >= 0 && (after.Page < 0 || before.Page == place.Page || after.Page != place.Page)) Insert(before.Page, before.Index + 1, id);
        else if (after.Page >= 0) Insert(after.Page, after.Index, id);
        else if (place.Page >= 0 && place.Page <= Layout.Pages.Count) Insert(place.Page, place.Index, id);
        else return false;
        return true;
    }

    /// <summary>Gives the item its shown name: the user's own, a folder's, or the one from Windows.</summary>
    public void Rename(Item item)
    {
        string name = item.Kind == ItemKind.Folder
            ? Folder(item.Id)?.Name ?? PersonalApps.Strings.Get("Folder")
            : Layout.Custom.GetValueOrDefault(item.Id)?.Name ?? item.BaseName;
        item.Name = name;
        // Only a new name gets a new key: working out every key on each read of the Apps folder loaded
        // the pinyin dictionary every time, and held the window thread for about 330 ms (measured).
        if (item.KeyFor == name) return;
        item.Key = NameKey.Of(name, item.Kind == ItemKind.File);
        item.KeyFor = name;
    }

    public IEnumerable<string> AllPlacedIds()
    {
        foreach (List<string> page in Layout.Pages)
            foreach (string id in page)
            {
                yield return id;
                if (Folder(id) is { } folder)
                    foreach (string inner in folder.Items) yield return inner;
            }
    }

    /// <summary>The folder holding this item, or null when it sits on a page.</summary>
    public string? FolderOf(string id)
    {
        // Asked for each search result at each keystroke: looked through in place, with nothing made.
        foreach ((string folder, FolderData data) in Layout.Folders)
            foreach (string item in data.Items)
                if (string.Equals(item, id, StringComparison.OrdinalIgnoreCase)) return folder;
        return null;
    }

    public (int Page, int Index) Find(string id)
    {
        for (int p = 0; p < Layout.Pages.Count; p++)
        {
            int i = Layout.Pages[p].FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) return (p, i);
        }
        return (-1, -1);
    }

    /// <summary>Puts an item at the end of the last page, or on a new page when that one is full.</summary>
    public void Append(string id)
    {
        if (Layout.Pages.Count == 0 || Layout.Pages[^1].Count >= Capacity) Layout.Pages.Add(new List<string>());
        Layout.Pages[^1].Add(id);
    }

    /// <summary>Puts an item at a place on a page. A full page pushes its last item to the start of the next.</summary>
    public void Insert(int page, int index, string id)
    {
        while (Layout.Pages.Count <= page) Layout.Pages.Add(new List<string>());
        List<string> list = Layout.Pages[page];
        list.Insert(Math.Clamp(index, 0, list.Count), id);
        Normalize();
    }

    /// <summary>
    /// Takes an item off its page, out of its folder or out of the hidden ones. A folder left with one
    /// item gives way to it, in the folder's place (Gu's request, 24 Nov 2026); left with none, it
    /// disappears. Only an item leaving does this: a new empty folder keeps its first item.
    /// </summary>
    public void Take(string id)
    {
        foreach (List<string> page in Layout.Pages) page.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        Layout.Hidden.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        if (FolderOf(id) is { } folderId)
        {
            FolderData folder = Layout.Folders[folderId];
            folder.Items.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
            if (folder.Items.Count == 0) DropFolder(folderId);
            else if (folder.Items.Count == 1) Unfold(folderId, folder.Items[0]);
        }
    }

    /// <summary>A folder with one item left: the item takes the folder's place on its page.</summary>
    private void Unfold(string folderId, string last)
    {
        (int page, int index) = Find(folderId);
        if (page >= 0) Layout.Pages[page][index] = last;
        else Append(last);
        Layout.Folders.Remove(folderId);
        Items.Remove(folderId);
    }

    private void DropFolder(string folderId)
    {
        foreach (List<string> page in Layout.Pages) page.Remove(folderId);
        Layout.Folders.Remove(folderId);
        Items.Remove(folderId);
    }

    /// <summary>
    /// Pages keep no gaps and no overflow: anything past a full page moves to the start of the next,
    /// a new page is made when needed, and empty pages go (one page always stays).
    /// </summary>
    public void Normalize()
    {
        int capacity = Capacity;
        for (int p = 0; p < Layout.Pages.Count; p++)
        {
            List<string> page = Layout.Pages[p];
            if (page.Count <= capacity) continue;
            List<string> extra = page.GetRange(capacity, page.Count - capacity);
            page.RemoveRange(capacity, extra.Count);
            if (p + 1 == Layout.Pages.Count) Layout.Pages.Add(new List<string>());
            Layout.Pages[p + 1].InsertRange(0, extra);
        }
        Layout.Pages.RemoveAll(page => page.Count == 0);
        if (Layout.Pages.Count == 0) Layout.Pages.Add(new List<string>());
    }

    /// <summary>
    /// Holding one item over another and letting go: a folder with both, called "Folder", in the
    /// target's place. Onto a folder, the item joins it. Folders can't hold folders.
    /// </summary>
    public string? Combine(string targetId, string droppedId)
    {
        if (droppedId.StartsWith("folder:") || string.Equals(targetId, droppedId, StringComparison.OrdinalIgnoreCase)) return null;
        if (Folder(targetId) is { } existing)
        {
            // Already in it: to its end. Taken out first, a folder of two gave way and the item was lost.
            if (existing.Items.RemoveAll(x => string.Equals(x, droppedId, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                existing.Items.Add(droppedId);
                return targetId;
            }
            Lift(droppedId);
            existing.Items.Add(droppedId);
            // The page it was alone on goes (it stayed, empty, until the next start; a review's finding, 26 Nov 2026).
            Normalize();
            return targetId;
        }
        if (Find(targetId).Page < 0) return null;
        // Numbered before the item is lifted: a folder it leaves may give way, and its number isn't taken again.
        string id = FreeFolderId();
        Lift(droppedId);
        (int page, int index) = Find(targetId);
        MakeFolder(id, [targetId, droppedId]);
        Layout.Pages[page][index] = id;
        Normalize();
        return id;
    }

    /// <summary>The first folder number not in use.</summary>
    private string FreeFolderId()
    {
        int number = 1;
        while (Layout.Folders.ContainsKey($"folder:{number}")) number++;
        return $"folder:{number}";
    }

    /// <summary>A folder called "Folder" holding these items, with its own item; placing it is the caller's.</summary>
    private void MakeFolder(string id, List<string> items)
    {
        Layout.Folders[id] = new FolderData { Name = PersonalApps.Strings.Get("Folder"), Items = items };
        Item folder = new() { Id = id, Kind = ItemKind.Folder };
        Items[id] = folder;
        Rename(folder);
        DoneNaming();
    }

    /// <summary>
    /// Picks an item up to put it somewhere else (a drag, a drop into a folder): off its page or out of
    /// its folder, and the items after it move forward across the pages that were full, as if it had
    /// gone (Gu, 9 Dec 2026). The pages keep their number until the next <see cref="Normalize"/>, a page
    /// left empty included, so a page counted during a drag is still the same page.
    /// </summary>
    public void Lift(string id) => CloseUpAfter(Pick(id));

    /// <summary>
    /// Picks an item up off its page for a drag, its place left open: nothing moves forward yet, so while it is
    /// held over its own page the next page stays as it was (Gu, 11 Dec 2026). Returns which pages were full,
    /// for <see cref="CloseUpAfter"/> once it leaves the page.
    /// </summary>
    public bool[] Pick(string id)
    {
        bool[] full = FullPages(Capacity);
        Take(id);
        return full;
    }

    /// <summary>The items after the place an item was picked up from move forward across the pages that were full (see <see cref="Lift"/>).</summary>
    public void CloseUpAfter(bool[] wasFull) => CloseUp(wasFull);

    /// <summary>A copy of the pages, to go back to during a drag.</summary>
    public List<List<string>> CopyPages() => Layout.Pages.Select(page => new List<string>(page)).ToList();

    /// <summary>The pages as copied, in the same list (the grid holds on to it).</summary>
    public void SetPages(List<List<string>> pages)
    {
        Layout.Pages.Clear();
        Layout.Pages.AddRange(pages.Select(page => new List<string>(page)));
    }

    /// <summary>A folder with nothing in it yet, at the end of a page, from the empty-space menu.</summary>
    public string NewFolder(int page)
    {
        string id = FreeFolderId();
        MakeFolder(id, []);
        Insert(Math.Min(page, Layout.Pages.Count - 1), Capacity, id);
        return id;
    }

    /// <summary>Remove folder: its items go back onto the page, where the folder was. An empty one leaves a place the items after it fill.</summary>
    public void Dissolve(string folderId)
    {
        if (Folder(folderId) is not { } folder) return;
        (int page, int index) = Find(folderId);
        // On no page: nothing to put back (Repair keeps every folder on a page; this is in case).
        if (page < 0) return;
        bool[] full = FullPages(Capacity);
        Layout.Pages[page].RemoveAt(index);
        Layout.Pages[page].InsertRange(index, folder.Items);
        Layout.Folders.Remove(folderId);
        Items.Remove(folderId);
        CloseUp(full);
        Normalize();
    }

    /// <summary>Hide, for apps: off the grid and out of search, listed with the hidden ones to show again.</summary>
    public void Hide(string id)
    {
        bool[] full = FullPages(Capacity);
        Take(id);
        Opened(id);
        Layout.Hidden.Add(id);
        CloseUp(full);
        Normalize();
    }

    /// <summary>A hidden app shown again joins the end of the last page, like a new one.</summary>
    public void Unhide(string id)
    {
        Take(id);
        Append(id);
        Normalize();
    }

    /// <summary>An app installed while the Launchpad was in use and not opened since: it shows a dot.</summary>
    public bool IsNew(string id) => Layout.New.Contains(id, StringComparer.OrdinalIgnoreCase);

    /// <summary>The app was opened (or hidden, or removed): it is no longer new. True when it was.</summary>
    public bool Opened(string id) => Layout.New.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>How many hidden apps there are to show.</summary>
    public int HiddenCount => Layout.Hidden.Count(Items.ContainsKey);

    /// <summary>
    /// Remove: the item leaves the Launchpad for good, from the grid, a folder or the hidden ones. An
    /// app is kept in the removed list so it isn't added again as new; Windows and the app itself are
    /// untouched. Reset layout brings removed apps back.
    /// </summary>
    public void Remove(string id)
    {
        bool[] full = FullPages(Capacity);
        Take(id);
        Layout.Custom.Remove(id);
        Opened(id);
        if (id.StartsWith("app:"))
        {
            if (!Layout.Removed.Contains(id, StringComparer.OrdinalIgnoreCase)) Layout.Removed.Add(id);
        }
        else Items.Remove(id);
        CloseUp(full);
        Normalize();
    }

    /// <summary>Adds a file, folder or link the user chose. Nothing happens if it is already there.</summary>
    public string Add(string path)
    {
        string id = path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "url:" + path : "path:" + path;
        if (AllPlacedIds().Contains(id, StringComparer.OrdinalIgnoreCase)) return id;
        if (Make(id, look: true) is { } item)
        {
            Items[id] = item;
            Rename(item);
            DoneNaming();
        }
        Append(id);
        Normalize();
        return id;
    }

    public void SetName(string id, string name)
    {
        name = name.Trim();
        if (Folder(id) is { } folder)
        {
            if (name.Length > 0) folder.Name = name;
        }
        else
        {
            CustomData custom = Layout.Custom.GetValueOrDefault(id) ?? new CustomData();
            custom.Name = name.Length == 0 || (Get(id)?.BaseName == name) ? null : name;
            Keep(id, custom);
        }
        if (Get(id) is { } item) Rename(item);
        DoneNaming();
    }

    public void SetIcon(string id, string? file)
    {
        CustomData custom = Layout.Custom.GetValueOrDefault(id) ?? new CustomData();
        custom.Icon = file;
        Keep(id, custom);
    }

    /// <summary>The icon editor's adjustments for an item; null puts the icon back as Launchpad draws it.</summary>
    public void SetLook(string id, IconLook? look)
    {
        CustomData custom = Layout.Custom.GetValueOrDefault(id) ?? new CustomData();
        custom.Look = look == null || look.IsUsual ? null : look;
        Keep(id, custom);
    }

    public IconLook? Look(string id) => Layout.Custom.GetValueOrDefault(id)?.Look;

    /// <summary>True when the icon editor gave the item a picture of its own.</summary>
    public bool HasOwnPicture(string id) => Layout.Custom.GetValueOrDefault(id)?.Icon != null;

    /// <summary>Changes whenever an item's adjustments do; part of what tells a tile to draw again.</summary>
    public string LookKey(string id) => Look(id)?.Key ?? "";

    private void Keep(string id, CustomData custom)
    {
        if (custom.Name == null && custom.Icon == null && custom.Look == null) Layout.Custom.Remove(id);
        else Layout.Custom[id] = custom;
    }

    /// <summary>
    /// A smaller grid moves each page's overflow onto the next page. A larger one fills the room it
    /// makes: items move forward from the pages after, so no page is left with a gap the grid made.
    /// A page that wasn't full before keeps the room it had, and the page after it starts where it did.
    /// </summary>
    public void SetGrid(string grid)
    {
        int before = Capacity;
        bool[] full = FullPages(before);
        Layout.Grid = grid;
        if (Capacity > before) CloseUp(full);
        Normalize();
    }

    /// <summary>Which pages hold as many items as a page of that size can.</summary>
    private bool[] FullPages(int capacity) => Layout.Pages.Select(page => page.Count >= capacity).ToArray();

    /// <summary>
    /// After items leave or the pages grow: each run of pages that were full, together with the page
    /// that ends the run, is poured again into pages of the current size in the same order, so the
    /// items after a gap move forward, across pages too. A page that wasn't full keeps its room, and
    /// the page after it still starts a page. Called before empty pages are dropped, so the pages
    /// line up with <paramref name="wasFull"/>; a run poured into fewer pages keeps its number of
    /// pages with empty ones at its end, for <see cref="Normalize"/> to drop (a drag still under way
    /// counts on them).
    /// </summary>
    private void CloseUp(bool[] wasFull)
    {
        int capacity = Capacity;
        List<List<string>> pages = new();
        List<string> run = new();
        int runPages = 0;
        for (int p = 0; p < Layout.Pages.Count; p++)
        {
            run.AddRange(Layout.Pages[p]);
            runPages++;
            if (p < wasFull.Length && wasFull[p]) continue;
            Pour(run, runPages, pages, capacity);
            run.Clear();
            runPages = 0;
        }
        Pour(run, runPages, pages, capacity);
        // The same list, filled again, as the grid holds on to it.
        Layout.Pages.Clear();
        Layout.Pages.AddRange(pages);
    }

    private static void Pour(List<string> run, int runPages, List<List<string>> pages, int capacity)
    {
        int start = pages.Count;
        for (int i = 0; i < run.Count; i += capacity) pages.Add(run.GetRange(i, Math.Min(capacity, run.Count - i)));
        while (pages.Count - start < runPages) pages.Add(new List<string>());
    }

    /// <summary>
    /// Every app A to Z again, with no folders and nothing hidden or removed. Only the places go (Gu, 12 Dec 2026): the
    /// files, folders and links added by hand stay, after the apps in the order they had; names and icons changed in the
    /// icon editor stay, and so do a PC folder's pinned left pane and each folder's order and groups. Before, Reset took
    /// all of that too, though it said only folders and order would go.
    /// </summary>
    public void Reset(List<AppEntry> apps)
    {
        Store.SaveLayout(Layout, forceBackup: true);
        LayoutData before = Layout;
        List<string> added = AllPlacedIds().Where(id => !id.StartsWith("app:", StringComparison.Ordinal) && !id.StartsWith("folder:", StringComparison.Ordinal)).ToList();
        Layout = new LayoutData { Grid = before.Grid, Custom = before.Custom, Sidebar = before.Sidebar, Sorts = before.Sorts, Groups = before.Groups };
        // The added files and folders as they are known (their kind, whether they are there, their icon): looked at
        // again, one on a drive that isn't there held the window thread.
        Dictionary<string, Item> had = new(Items, StringComparer.OrdinalIgnoreCase);
        Items.Clear();
        Merge(apps, sortAll: true);
        foreach (string id in added)
        {
            if ((had.GetValueOrDefault(id) ?? Make(id)) is not { } item) continue;
            Items[id] = item;
            Rename(item);
            Append(id);
        }
        Normalize();
        DoneNaming();
        if (added.Count > 0) Changed?.Invoke();
    }

    public string Snapshot() => JsonSerializer.Serialize(Layout, StoreJson.Default.LayoutData);

    public void Restore(string snapshot)
    {
        Layout = JsonSerializer.Deserialize(snapshot, StoreJson.Default.LayoutData) ?? Layout;
        RepairAndLog();
        foreach (string id in AllPlacedIds().Concat(Layout.Hidden).ToList())
        {
            if (!Items.ContainsKey(id) && Make(id) is { } item) Items[id] = item;
        }
        foreach (Item item in Items.Values) Rename(item);
        Normalize();
        DoneNaming();
    }

    /// <summary>Saves the layout in the background (see <see cref="Store.SaveLayoutSoon"/>).</summary>
    public void Save() => Store.SaveLayoutSoon(Layout);

    public void RaiseChanged() => Changed?.Invoke();

    /// <summary>Names were given: the pinyin dictionary goes, and apps get their other names again (a rename can add Windows' own as one).</summary>
    private void DoneNaming()
    {
        NameKey.ReleaseDictionary();
        OtherNames.Give(Items.Values);
    }
}
