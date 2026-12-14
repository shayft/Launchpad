using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Launchpad.Model;

/// <summary>
/// What a folder from the PC can do to its files inside Launchpad, as Explorer does it (Gu, 10 Dec 2026: "all the
/// functions that i can do in explorer"). Copying, moving, deleting and renaming are Windows' own (SHFileOperation):
/// its progress window, its questions when a name is taken, the Recycle Bin. The clipboard holds files as Explorer
/// puts them there, so Explorer pastes what Launchpad cut or copied and the other way round. New items are made
/// from Windows' own New menu, ZIP files with .NET's own. Each change is noted in <see cref="Journal"/> for Undo.
/// The calls that may show a Windows window (progress, a question) run on the caller's thread and wait: call them
/// off the window thread.
/// </summary>
internal static partial class FileOps
{
    private const uint FoMove = 1, FoCopy = 2, FoDelete = 3, FoRename = 4;
    private const ushort FofRenameOnCollision = 0x8, FofNoConfirmation = 0x10, FofAllowUndo = 0x40, FofNoConfirmMkdir = 0x200, FofWantNukeWarning = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref FileOperation op);

    /// <summary>Paths as the operation wants them: each ended by a nul, the whole by another.</summary>
    private static string List(IEnumerable<string> paths) => string.Concat(paths.Select(p => p + '\0')) + '\0';

    private static bool Run(nint owner, uint func, IEnumerable<string> from, string? to, ushort flags)
    {
        FileOperation op = new() { Window = owner, Func = func, From = List(from), To = to == null ? null : to + "\0\0", Flags = flags };
        return SHFileOperation(ref op) == 0 && !op.Aborted;
    }

    /// <summary>
    /// Copies into <paramref name="folder"/>; items from that folder itself become "name - Copy", as Explorer names them,
    /// those from elsewhere keep their names (Windows asks when one is taken). The two go as two copies: together, the
    /// ones from here met Windows' "same file name" error (a review's finding, 13 Dec 2026). The paths made, or null when cancelled.
    /// </summary>
    public static List<string>? Copy(nint owner, IReadOnlyList<string> paths, string folder)
    {
        HashSet<string> before = Names(folder);
        List<string> here = paths.Where(p => SameFolder(Path.GetDirectoryName(p), folder)).ToList();
        List<string> elsewhere = paths.Where(p => !here.Contains(p)).ToList();
        bool ran = false;
        if (elsewhere.Count > 0) ran |= Run(owner, FoCopy, elsewhere, folder, FofAllowUndo | FofNoConfirmMkdir);
        if (here.Count > 0) ran |= Run(owner, FoCopy, here, folder, FofAllowUndo | FofNoConfirmMkdir | FofRenameOnCollision);
        List<string> made = CopiesMade(paths, before, Names(folder), p => Directory.Exists(p)).Select(n => Path.Combine(folder, n)).ToList();
        // Copied over a file of the same name: nothing new to undo, but it was copied.
        if (made.Count > 0) Journal.Add(new Change("copy", made, null));
        return ran || made.Count > 0 ? made : null;
    }

    /// <summary>
    /// The names new in a folder that copies of <paramref name="paths"/> took: an item's own name, or one Windows made from
    /// it ("a - Copy.txt", "a - 副本.txt", "a (2).txt"). Not any other new name: a download that finished meanwhile was
    /// counted as copied, and Undo sent it to the Recycle Bin (a review's finding, 13 Dec 2026).
    /// </summary>
    internal static List<string> CopiesMade(IEnumerable<string> paths, HashSet<string> before, HashSet<string> after, Func<string, bool> isFolder)
    {
        List<(string Stem, string Ext, string Name)> items = paths.Select(p =>
        {
            string name = Path.GetFileName(p.TrimEnd('\\'));
            bool folder = isFolder(p);
            return (folder ? name : Path.GetFileNameWithoutExtension(name), folder ? "" : Path.GetExtension(name), name);
        }).ToList();
        return after.Where(n => !before.Contains(n) && items.Any(i => n.Equals(i.Name, StringComparison.OrdinalIgnoreCase)
            || n.Length > i.Stem.Length + 1 + i.Ext.Length && n.StartsWith(i.Stem + " ", StringComparison.OrdinalIgnoreCase) && n.EndsWith(i.Ext, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>Moves into <paramref name="folder"/>. The pairs moved (from, to), or null when cancelled.</summary>
    public static List<(string From, string To)>? Move(nint owner, IReadOnlyList<string> paths, string folder)
    {
        List<string> moving = paths.Where(p => !SameFolder(Path.GetDirectoryName(p), folder) && !IsInside(folder, p)).ToList();
        if (moving.Count == 0) return new();
        HashSet<string> before = Names(folder);
        Dictionary<string, bool> wasFolder = moving.ToDictionary(p => p, p => Directory.Exists(p), StringComparer.OrdinalIgnoreCase);
        if (!Run(owner, FoMove, moving, folder, FofAllowUndo | FofNoConfirmMkdir)) return null;
        List<(string From, string To)> moved = Landed(moving.Where(p => !Exists(p)).ToList(), folder, before, Names(folder), p => wasFolder.GetValueOrDefault(p), out List<(string, string)> undoable);
        if (undoable.Count > 0) Journal.Add(new Change("move", null, undoable));
        return moved;
    }

    /// <summary>
    /// Where the items moved into <paramref name="folder"/> landed, from its names before and after: under their own
    /// name (also when it replaced a file of that name), or under the one Windows gave when the name was taken and
    /// "keep both" was chosen ("name (2).txt"). What can be moved back is in <paramref name="undoable"/>: a folder
    /// merged into one already there is left out, as undoing it would carry back what that folder held before.
    /// </summary>
    internal static List<(string From, string To)> Landed(IReadOnlyList<string> gone, string folder, HashSet<string> before, HashSet<string> after, Func<string, bool> isFolder, out List<(string, string)> undoable)
    {
        List<(string, string)> moved = new();
        undoable = new();
        HashSet<string> fresh = new(after.Where(n => !before.Contains(n)), StringComparer.OrdinalIgnoreCase);
        // Items whose own name was free first, so they don't take another item's renamed copy.
        foreach (string from in gone.OrderBy(p => before.Contains(Path.GetFileName(p))))
        {
            string name = Path.GetFileName(from);
            if (fresh.Remove(name))
            {
                moved.Add((from, Path.Combine(folder, name)));
                undoable.Add((from, Path.Combine(folder, name)));
                continue;
            }
            // Its name was free, yet it isn't there: nothing to say where it went.
            if (!before.Contains(name)) continue;
            // The name was taken: kept both (a numbered name new here), replaced, or (a folder) merged.
            bool dir = isFolder(from);
            string stem = dir ? name : Path.GetFileNameWithoutExtension(name), ext = dir ? "" : Path.GetExtension(name);
            string? renamed = fresh.Where(n => n.Length > stem.Length + ext.Length + 3
                && n.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase) && n.EndsWith(")" + ext, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(n[(stem.Length + 2)..^(ext.Length + 1)], out _)).OrderBy(n => n.Length).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            string to = Path.Combine(folder, renamed ?? name);
            if (renamed != null) fresh.Remove(renamed);
            moved.Add((from, to));
            if (renamed != null || !dir) undoable.Add((from, to));
        }
        return moved;
    }

    /// <summary>
    /// To the Recycle Bin (Windows warns first if one is too big for it), or for good, which Windows asks about first
    /// (<paramref name="ask"/> false only for the tests). False when cancelled.
    /// </summary>
    public static bool Delete(nint owner, IReadOnlyList<string> paths, bool forGood, bool ask = true) => Delete(owner, paths, forGood, out _, ask);

    /// <param name="noted">The deletion as Undo knows it (none for good), so a toast's Undo can turn back this one rather than whatever was changed last.</param>
    public static bool Delete(nint owner, IReadOnlyList<string> paths, bool forGood, out Change? noted, bool ask = true)
    {
        noted = null;
        DateTime when = DateTime.Now.AddSeconds(-2);
        bool done = forGood ? Run(owner, FoDelete, paths, null, ask ? (ushort)0 : FofNoConfirmation) : Run(owner, FoDelete, paths, null, FofAllowUndo | FofNoConfirmation | FofWantNukeWarning);
        List<string> gone = paths.Where(p => !Exists(p)).ToList();
        if (!forGood && gone.Count > 0) Journal.Add(noted = new Change("delete", gone, null) { When = when });
        return done && gone.Count > 0;
    }

    /// <summary>A new name in the same folder; an error Windows shows itself (a name taken, a file in use). False when not done.</summary>
    public static bool Rename(nint owner, string path, string name)
    {
        string to = Path.Combine(Path.GetDirectoryName(path) ?? "", name);
        if (string.Equals(path, to, StringComparison.Ordinal)) return false;
        if (!Run(owner, FoRename, new[] { path }, to, FofAllowUndo)) return false;
        if (!Exists(to)) return false;
        Journal.Add(new Change("rename", null, new() { (path, to) }));
        return true;
    }

    /// <summary>
    /// Several items given one name, as Explorer does it: the first takes it, the others "name (2)", "name (3)"…, each
    /// file keeping its own extension. The name is typed over the first item's whole name, so the first item's own
    /// extension, if it is still there, is left off the shared part; anything else typed (a folder's "Vol.2026", a dot
    /// in the middle) is kept. The pairs renamed.
    /// </summary>
    public static List<(string From, string To)> RenameAll(nint owner, IReadOnlyList<string> paths, string name)
    {
        if (paths.Count == 0) return new();
        string firstExt = Directory.Exists(paths[0]) ? "" : Path.GetExtension(paths[0]);
        string stem = firstExt.Length > 0 && name.Length > firstExt.Length && name.EndsWith(firstExt, StringComparison.OrdinalIgnoreCase) ? name[..^firstExt.Length] : name;
        // A name something else in the folder has is passed over for the next number, and one an item being renamed has
        // now is free, as that item moves on (see RenameMany). Before, either one left the item as it was, unsaid: y.txt
        // and x.txt renamed "x" kept y.txt (a review's finding, 13 Dec 2026).
        HashSet<string> renaming = new(paths, StringComparer.OrdinalIgnoreCase);
        List<(string From, string To)> moves = new();
        int number = 1;
        foreach (string path in paths)
        {
            string ext = Directory.Exists(path) ? "" : Path.GetExtension(path);
            string folder = Path.GetDirectoryName(path) ?? "";
            string to;
            do
            {
                to = Path.Combine(folder, (number == 1 ? stem : $"{stem} ({number})") + ext);
                number++;
            }
            while (!string.Equals(path, to, StringComparison.OrdinalIgnoreCase) && Exists(to) && !renaming.Contains(to));
            if (!string.Equals(path, to, StringComparison.Ordinal)) moves.Add((path, to));
        }
        List<(string From, string To)> done = RenameMany(owner, moves);
        if (done.Count > 0) Journal.Add(new Change("rename", null, done));
        return done;
    }

    /// <summary>
    /// Renames in an order that frees each name before it is taken; items that would each take another's name go by a
    /// passing name first. A name taken by anything else is left alone. What was renamed, from where each item was to
    /// where it is, in the order done.
    /// </summary>
    private static List<(string From, string To)> RenameMany(nint owner, List<(string From, string To)> moves)
    {
        List<(string From, string To)> done = new();
        // Each item's first place, kept through a passing name.
        List<(string First, string From, string To)> left = moves.Select(m => (m.From, m.From, m.To)).ToList();
        while (left.Count > 0)
        {
            bool progress = false;
            for (int i = 0; i < left.Count; i++)
            {
                (string first, string from, string to) = left[i];
                bool taken = Exists(to) && !string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
                // Another item has the name and is still to move: this one waits for it.
                if (taken && left.Any(o => string.Equals(o.From, to, StringComparison.OrdinalIgnoreCase))) continue;
                left.RemoveAt(i--);
                progress = true;
                if (!taken && Run(owner, FoRename, new[] { from }, to, FofAllowUndo) && Exists(to)) done.Add((first, to));
            }
            if (progress || left.Count == 0) continue;
            // Each waits for another (a.txt and "a (2).txt" swapping names): one steps aside.
            (string f0, string from0, string to0) = left[0];
            bool dir = Directory.Exists(from0);
            string aside = Unique(Path.GetDirectoryName(from0) ?? "", "~launchpad " + Guid.NewGuid().ToString("N")[..8] + (dir ? "" : Path.GetExtension(from0)), dir);
            if (Run(owner, FoRename, new[] { from0 }, aside, FofAllowUndo) && Exists(aside)) left[0] = (f0, aside, to0);
            else left.RemoveAt(0);
        }
        return done;
    }

    private static HashSet<string> Names(string folder)
    {
        try
        {
            return new(Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public static bool SameFolder(string? a, string? b) =>
        a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>A folder is never moved or copied into itself.</summary>
    public static bool IsInside(string folder, string item) =>
        (folder.TrimEnd('\\') + "\\").StartsWith(item.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>A name not yet used in the folder: "name", then "name (2)", "name (3)"…, as Explorer counts.</summary>
    public static string Unique(string folder, string name, bool isFolder)
    {
        string stem = isFolder ? name : Path.GetFileNameWithoutExtension(name), ext = isFolder ? "" : Path.GetExtension(name);
        string path = Path.Combine(folder, name);
        for (int i = 2; Exists(path); i++) path = Path.Combine(folder, $"{stem} ({i}){ext}");
        return path;
    }

    // The clipboard, as Explorer fills it: the files (CF_HDROP), and whether they were cut ("Preferred DropEffect": 2) or copied (1).

    private const uint CfHdrop = 15;
    private const uint GmemMoveable = 0x2;

    /// <summary>Files on the clipboard for Explorer and Launchpad to paste; cut ones move. Runs on a thread with a message loop or the shell thread.</summary>
    public static bool SetClipboardFiles(IReadOnlyList<string> paths, bool cut)
    {
        if (paths.Count == 0 || !Open()) return false;
        try
        {
            EmptyClipboard();
            // DROPFILES: where the names start (20), a point, whether from the non-client area, and wide characters.
            byte[] names = Encoding.Unicode.GetBytes(List(paths));
            nint drop = GlobalAlloc(GmemMoveable, (nuint)(20 + names.Length));
            nint at = GlobalLock(drop);
            Marshal.WriteInt32(at, 0, 20);
            Marshal.WriteInt64(at, 4, 0);
            Marshal.WriteInt32(at, 12, 0);
            Marshal.WriteInt32(at, 16, 1);
            Marshal.Copy(names, 0, at + 20, names.Length);
            GlobalUnlock(drop);
            SetClipboardData(CfHdrop, drop);
            nint effect = GlobalAlloc(GmemMoveable, 4);
            Marshal.WriteInt32(GlobalLock(effect), cut ? 2 : 1);
            GlobalUnlock(effect);
            SetClipboardData(RegisterClipboardFormatW("Preferred DropEffect"), effect);
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>The files on the clipboard, and whether they were cut; null when it holds none.</summary>
    public static (List<string> Paths, bool Cut)? ClipboardFiles()
    {
        if (!IsClipboardFormatAvailable(CfHdrop) || !Open()) return null;
        try
        {
            nint drop = GetClipboardData(CfHdrop);
            if (drop == 0) return null;
            List<string> paths = DroppedPaths(drop);
            bool cut = false;
            nint effect = GetClipboardData(RegisterClipboardFormatW("Preferred DropEffect"));
            if (effect != 0 && GlobalLock(effect) is var p && p != 0)
            {
                cut = (Marshal.ReadInt32(p) & 2) != 0;
                GlobalUnlock(effect);
            }
            return (paths, cut);
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// Opens the clipboard, trying again for up to a quarter of a second: Windows' clipboard history, and other
    /// programs watching it, open it for a moment after each change, and an open that comes then fails.
    /// </summary>
    private static bool Open()
    {
        for (int i = 0; i < 12; i++)
        {
            if (OpenClipboard(0)) return true;
            Thread.Sleep(20);
        }
        return false;
    }

    /// <summary>The names in a CF_HDROP block.</summary>
    private static unsafe List<string> DroppedPaths(nint drop)
    {
        uint count = DragQueryFileW(drop, 0xFFFFFFFF, null, 0);
        List<string> paths = new();
        for (uint i = 0; i < count; i++)
        {
            uint length = DragQueryFileW(drop, i, null, 0);
            char[] buffer = new char[length + 1];
            fixed (char* p = buffer) DragQueryFileW(drop, i, p, length + 1);
            paths.Add(new string(buffer, 0, (int)length));
        }
        return paths;
    }

    /// <summary>Whether there is something to paste: files, as from Explorer.</summary>
    public static bool CanPaste => IsClipboardFormatAvailable(CfHdrop);

    /// <summary>
    /// Pastes the clipboard's files into <paramref name="folder"/>: copied ones are copied (in their own folder as "name -
    /// Copy"), cut ones moved, and the clipboard emptied after, as Explorer does. The paths that are new there.
    /// </summary>
    public static List<string> Paste(nint owner, string folder)
    {
        if (ClipboardFiles() is not { } clip) return new();
        if (clip.Cut)
        {
            List<(string From, string To)>? moved = Move(owner, clip.Paths, folder);
            if (moved != null && Open())
            {
                EmptyClipboard();
                CloseClipboard();
            }
            return moved?.Select(m => m.To).ToList() ?? new();
        }
        return Copy(owner, clip.Paths, folder) ?? new();
    }

    // The Recycle Bin: each item deleted to it on a drive leaves "$R…" (the item) and "$I…" (where it was, when) in
    // that drive's $Recycle.Bin\<the user's id>. Putting one back is moving its $R to where its $I says, as Windows'
    // own Restore does.

    /// <summary>Puts an item deleted since <paramref name="since"/> back where it was. False when it isn't in the Recycle Bin.</summary>
    public static bool Restore(string original, DateTime since)
    {
        try
        {
            string? sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            string? root = Path.GetPathRoot(original);
            if (sid == null || root == null) return false;
            string bin = Path.Combine(root, "$Recycle.Bin", sid);
            if (!Directory.Exists(bin) || Exists(original)) return false;
            foreach (string info in Directory.EnumerateFiles(bin, "$I*").OrderByDescending(File.GetLastWriteTime))
            {
                // One record that can't be read (cut short, in use, a date out of range) is passed over: it ended the search,
                // and the item meant, further on, wasn't put back.
                string path;
                DateTime deleted;
                try
                {
                    byte[] bytes = File.ReadAllBytes(info);
                    if (bytes.Length < 28) continue;
                    long version = BitConverter.ToInt64(bytes, 0);
                    deleted = DateTime.FromFileTime(BitConverter.ToInt64(bytes, 16));
                    int length = version >= 2 ? Math.Max(0, BitConverter.ToInt32(bytes, 24) - 1) : 0;
                    if (version >= 2 && 28 + length * 2L > bytes.Length) continue;
                    path = version >= 2
                        ? Encoding.Unicode.GetString(bytes, 28, length * 2)
                        : Encoding.Unicode.GetString(bytes, 24, Math.Min(520, bytes.Length - 24)).TrimEnd('\0');
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    continue;
                }
                if (!string.Equals(path, original, StringComparison.OrdinalIgnoreCase) || deleted < since) continue;
                string item = Path.Combine(bin, "$R" + Path.GetFileName(info)[2..]);
                if (Directory.Exists(item)) Directory.Move(item, original);
                else if (File.Exists(item)) File.Move(item, original);
                else continue;
                File.Delete(info);
                return true;
            }
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"restore {original}: {e.Message}");
        }
        return false;
    }

    // Windows' New menu: the kinds of file whose entry in the registry has a "ShellNew" key, made as it says: empty
    // (NullFile), from a template (FileName) or from its bytes (Data). Those run by a command (Shortcut) are left out.
    // A text document is always there.

    /// <summary>A kind of item the New menu makes: its extension (empty for a folder), and how.</summary>
    internal sealed record NewKind(string Extension, string? Template, byte[]? Data)
    {
        public bool IsFolder => Extension.Length == 0;
    }

    private static List<NewKind>? _newKinds;

    /// <summary>A new folder: the first of <see cref="NewKinds"/>, and Ctrl+Shift+N's, which needs no reading of the list.</summary>
    public static readonly NewKind Folder = new("", null, null);

    /// <summary>Windows' New menu's kinds, a folder first; read once (about a tenth of a second), off the window thread.</summary>
    public static List<NewKind> NewKinds()
    {
        if (_newKinds != null) return _newKinds;
        List<NewKind> kinds = new() { Folder };
        // Windows' own key, shared: not closed here.
        Microsoft.Win32.RegistryKey root = Microsoft.Win32.Registry.ClassesRoot;
        foreach (string ext in root.GetSubKeyNames().Where(n => n.StartsWith('.') && n.Length > 1))
        {
            try
            {
                using Microsoft.Win32.RegistryKey? key = root.OpenSubKey(ext);
                if (key == null) continue;
                Microsoft.Win32.RegistryKey? shellNew = key.OpenSubKey("ShellNew");
                if (shellNew == null && key.GetValue(null) is string progId && progId.Length > 0)
                    shellNew = key.OpenSubKey(progId + "\\ShellNew");
                if (shellNew == null) continue;
                using (shellNew)
                {
                    if (shellNew.GetValue("Command") != null || shellNew.GetValue("Directory") != null) continue;
                    if (shellNew.GetValue("NullFile") != null) kinds.Add(new NewKind(ext, null, null));
                    else if (shellNew.GetValue("FileName") is string file && Template(file) is { } template) kinds.Add(new NewKind(ext, template, null));
                    else if (shellNew.GetValue("Data") is byte[] data) kinds.Add(new NewKind(ext, null, data));
                    else if (shellNew.GetValue("Data") is string text) kinds.Add(new NewKind(ext, null, Encoding.Default.GetBytes(text)));
                }
            }
            catch (Exception) { }
        }
        // A text document always (Gu, 12 Dec 2026): Windows' own entry for it can be missing (this PC's .txt has no
        // ShellNew, so Explorer's New menu lacks it too).
        if (!kinds.Any(k => k.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase))) kinds.Add(new NewKind(".txt", null, null));
        return _newKinds = kinds;
    }

    private static string? Template(string file)
    {
        if (Path.IsPathRooted(file)) return File.Exists(file) ? file : null;
        string[] places =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew"),
            Environment.GetFolderPath(Environment.SpecialFolder.Templates),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonTemplates),
        };
        return places.Where(p => p.Length > 0).Select(p => Path.Combine(p, Environment.ExpandEnvironmentVariables(file))).FirstOrDefault(File.Exists);
    }

    /// <summary>Makes a new item called <paramref name="name"/> (made unique) in the folder. Its path.</summary>
    public static string Create(string folder, NewKind kind, string name)
    {
        string path = Unique(folder, kind.IsFolder ? name : name + kind.Extension, kind.IsFolder);
        if (kind.IsFolder) Directory.CreateDirectory(path);
        else if (kind.Template != null) File.Copy(kind.Template, path);
        else File.WriteAllBytes(path, kind.Data ?? Array.Empty<byte>());
        Journal.Add(new Change("new", new() { path }, null));
        return path;
    }

    /// <summary>
    /// Compress to ZIP, as Explorer's: one item's ZIP takes its name, several take the first one's; a folder goes in
    /// with its own name. The ZIP's path. Runs off the window thread: a big folder takes a while.
    /// </summary>
    public static string Compress(IReadOnlyList<string> paths, string folder)
    {
        string first = paths[0];
        string zip = Unique(folder, (Directory.Exists(first) ? Path.GetFileName(first.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(first)) + ".zip", false);
        try
        {
            using ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            foreach (string path in paths)
            {
                if (File.Exists(path))
                {
                    archive.CreateEntryFromFile(path, Path.GetFileName(path), CompressionLevel.Optimal);
                    continue;
                }
                string top = Path.GetDirectoryName(path.TrimEnd('\\')) ?? path;
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    archive.CreateEntryFromFile(file, Path.GetRelativePath(top, file).Replace('\\', '/'), CompressionLevel.Optimal);
                // Empty folders are kept as entries of their own.
                foreach (string dir in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories).Append(path))
                    if (!Directory.EnumerateFileSystemEntries(dir).Any()) archive.CreateEntry(Path.GetRelativePath(top, dir).Replace('\\', '/') + "/");
            }
        }
        catch
        {
            // A file that couldn't be read (in use, no access): the half-made ZIP, made just now, goes; it was left behind.
            if (File.Exists(zip)) TryDelete(() => File.Delete(zip));
            throw;
        }
        Journal.Add(new Change("new", new() { zip }, null));
        return zip;
    }

    /// <summary>Extract all: a ZIP's contents into a new folder of its name beside it. The folder's path.</summary>
    public static string Extract(string zip)
    {
        string folder = Unique(Path.GetDirectoryName(zip) ?? "", Path.GetFileNameWithoutExtension(zip), true);
        try
        {
            ZipFile.ExtractToDirectory(zip, folder);
        }
        catch
        {
            // A damaged ZIP: the folder begun just now, and what was taken out so far, go.
            if (Directory.Exists(folder)) TryDelete(() => Directory.Delete(folder, recursive: true));
            throw;
        }
        Journal.Add(new Change("new", new() { folder }, null));
        return folder;
    }

    /// <summary>Takes away what a failed command made itself; an error then is only logged.</summary>
    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            PersonalApps.ThisApp.Log($"half-made item not removed: {e.Message}");
        }
    }

    /// <summary>
    /// Create shortcut: "name - Shortcut" beside the item, as Explorer names it, or in <paramref name="folder"/> (the
    /// Desktop, where the item's own folder can't be written to). Throws when it can't be made. Runs on the shell thread.
    /// </summary>
    public static string Shortcut(string target, string? folder = null)
    {
        folder ??= Path.GetDirectoryName(target.TrimEnd('\\')) ?? "";
        string name = Path.GetFileName(target.TrimEnd('\\'));
        string link = Unique(folder, (Directory.Exists(target) ? name : Path.GetFileNameWithoutExtension(name)) + " - Shortcut.lnk", false);
        Setup.MakeShortcut(target, link);
        Journal.Add(new Change("new", new() { link }, null));
        return link;
    }

    // Undo and redo, as Explorer keeps them for the changes made in it: a rename or a move is turned back, what was
    // made or copied goes to the Recycle Bin, and what was deleted to it comes back from it.

    /// <summary>One change: what it made or deleted (<see cref="Paths"/>), or what it renamed or moved (<see cref="Pairs"/>).</summary>
    internal sealed record Change(string Kind, List<string>? Paths, List<(string From, string To)>? Pairs)
    {
        /// <summary>When it was done: set again when it is redone (see <see cref="Journal.Redo"/>).</summary>
        public DateTime When { get; set; } = DateTime.Now;
    }

    internal static class Journal
    {
        private static readonly List<Change> Done = new(), Undone = new();

        /// <summary>Set while a change is undone or redone, so it isn't noted as a new one.</summary>
        [ThreadStatic] private static bool _replaying;

        public static void Add(Change change)
        {
            if (_replaying) return;
            lock (Done)
            {
                Done.Add(change);
                if (Done.Count > 30) Done.RemoveAt(0);
                Undone.Clear();
            }
        }

        public static Change? LastDone
        {
            get
            {
                lock (Done) return Done.Count > 0 ? Done[^1] : null;
            }
        }

        public static Change? LastUndone
        {
            get
            {
                lock (Done) return Undone.Count > 0 ? Undone[^1] : null;
            }
        }

        /// <summary>
        /// Turns the last change back, or <paramref name="which"/> (a deletion's toast: a rename made since was undone
        /// instead, and the files stayed in the Recycle Bin; a review's finding, 13 Dec 2026). True when it could be;
        /// false too when that change is no longer there to undo (undone already).
        /// </summary>
        public static bool Undo(nint owner, Change? which = null)
        {
            Change? c;
            lock (Done)
            {
                int at = which == null ? Done.Count - 1 : Done.FindLastIndex(x => ReferenceEquals(x, which));
                if (at < 0) return false;
                c = Done[at];
                Done.RemoveAt(at);
            }
            bool ok = Replay(owner, c, back: true);
            if (ok) lock (Done) Undone.Add(c);
            return ok;
        }

        /// <summary>Does again what was last undone. True when it could be.</summary>
        public static bool Redo(nint owner)
        {
            Change? c;
            lock (Done)
            {
                if (Undone.Count == 0) return false;
                c = Undone[^1];
                Undone.RemoveAt(Undone.Count - 1);
            }
            // Noted before it is done, as Delete notes it: undoing a deletion again looks in the Recycle Bin only for
            // what was deleted from then on, and a time taken after the deleting missed it (so Undo, Redo, Undo failed).
            DateTime when = DateTime.Now.AddSeconds(-2);
            bool ok = Replay(owner, c, back: false);
            // The same change again, not a copy: a deletion's toast undoes the one it names (see Undo), and after Undo
            // and Redo it found nothing (15 Dec 2026).
            if (ok)
                lock (Done)
                {
                    c.When = when;
                    Done.Add(c);
                }
            return ok;
        }

        private static bool Replay(nint owner, Change c, bool back)
        {
            _replaying = true;
            try
            {
                switch (c.Kind)
                {
                    case "rename":
                        // In an order that frees each name before it is taken back (x.txt to "x (2).txt" and y.txt to x.txt
                        // undone the other way round left x.txt where it was).
                        List<(string From, string To)> names = Enumerable.Reverse(c.Pairs ?? new())
                            .Select(p => back ? (p.To, p.From) : (p.From, p.To)).Where(m => Exists(m.Item1)).ToList();
                        return RenameMany(owner, names).Count > 0;
                    case "move":
                        bool any = false;
                        foreach ((string from, string to) in Enumerable.Reverse(c.Pairs ?? new()))
                        {
                            (string a, string b) = back ? (to, from) : (from, to);
                            if (!Exists(a) || Exists(b) && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) continue;
                            // A move Windows renamed on landing ("keep both": a.txt became "a (2).txt") is given its
                            // whole path, so it goes back under its own name and Redo finds it there; a move into the
                            // folder alone would keep the new name.
                            bool sameName = string.Equals(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
                            any |= Run(owner, FoMove, new[] { a }, sameName ? Path.GetDirectoryName(b) : b, FofAllowUndo | FofNoConfirmMkdir);
                        }
                        return any;
                    case "new":
                    case "copy":
                        if (back)
                        {
                            List<string> there = (c.Paths ?? new()).Where(Exists).ToList();
                            return there.Count > 0 && Run(owner, FoDelete, there, null, FofAllowUndo | FofNoConfirmation | FofWantNukeWarning);
                        }
                        // Made again from the Recycle Bin, where undoing put it.
                        return (c.Paths ?? new()).Count(p => Restore(p, c.When.AddSeconds(-5))) > 0;
                    case "delete":
                        if (back) return (c.Paths ?? new()).Count(p => Restore(p, c.When)) > 0;
                        List<string> again = (c.Paths ?? new()).Where(Exists).ToList();
                        return again.Count > 0 && Run(owner, FoDelete, again, null, FofAllowUndo | FofNoConfirmation | FofWantNukeWarning);
                }
                return false;
            }
            finally
            {
                _replaying = false;
            }
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint owner);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll")]
    private static partial nint SetClipboardData(uint format, nint data);

    [LibraryImport("user32.dll")]
    private static partial nint GetClipboardData(uint format);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterClipboardFormatW(string name);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint memory);

    [LibraryImport("shell32.dll")]
    private static unsafe partial uint DragQueryFileW(nint drop, uint index, char* file, uint length);
}
