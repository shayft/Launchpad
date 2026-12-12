using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Launchpad.Model;

/// <summary>
/// What a PC folder's Properties panel shows of an item, as Windows' own Properties window shows it (Gu, 12 Dec 2026:
/// "make the visual and function close to windows'"): its kind, the app it opens with, where it is, its size and size
/// on disk, its dates and attributes, whether Windows blocked it as downloaded; a drive's file system, space and
/// capacity; a shortcut's settings; and the Details tab, the file's properties as Windows lists them for its kind.
/// Everything in Windows' words and formats. Read off the window thread, on the shell thread.
/// </summary>
internal static partial class ItemProperties
{
    /// <summary>One item's General tab (and a drive's space, a shortcut's settings).</summary>
    internal sealed record Facts(
        string Path, string Name, bool IsFolder, bool IsDrive, string Type, string Location,
        long Size, long OnDisk, DateTime Created, DateTime Modified, DateTime Accessed, FileAttributes Attributes,
        bool Blocked, string? OpensWith, string? OpensWithExe, string? FileSystem, long Capacity, long Free,
        Setup.ShortcutFacts? Shortcut);

    /// <summary>An item's General tab; null when it can't be read (gone, no access). Runs on the shell thread.</summary>
    public static Facts? Read(string path)
    {
        try
        {
            bool drive = path.Length <= 3 && path.Length >= 2 && path[1] == ':';
            if (drive)
            {
                string root = path.Length == 2 ? path + "\\" : path;
                DriveInfo d = new(root);
                string label = d.IsReady ? d.VolumeLabel : "";
                return new Facts(root, label, true, true, Icons.DriveKind(root), "", 0, 0, default, default, default, FileAttributes.Directory, false, null, null,
                    d.IsReady ? d.DriveFormat : "", d.IsReady ? d.TotalSize : 0, d.IsReady ? d.TotalFreeSpace : 0, null);
            }
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists) return null;
            bool folder = info is DirectoryInfo;
            string ext = folder ? "" : System.IO.Path.GetExtension(path);
            string type = Icons.TypeName(ext, folder);
            // Windows writes a file's kind with its extension: "Text Document (.txt)".
            if (!folder && ext.Length > 0) type += $" ({ext.ToLowerInvariant()})";
            long size = info is FileInfo f ? f.Length : 0;
            (string? app, string? exe) = folder || ext.Length == 0 || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ? (null, null) : OpensWith(ext);
            Setup.ShortcutFacts? link = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ? Setup.ReadShortcut(path) : null;
            return new Facts(path, info.Name, folder, false, type, System.IO.Path.GetDirectoryName(path) ?? "", size, folder ? 0 : SizeOnDisk(path, size),
                info.CreationTime, info.LastWriteTime, info.LastAccessTime, info.Attributes, !folder && IsBlocked(path), app, exe, null, 0, 0, link);
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"properties: {e.GetType().Name} {e.Message}");
            return null;
        }
    }

    /// <summary>What a folder holds and its size on the disk, counted as Properties counts them (hidden items too); stops when told.</summary>
    public static (long Bytes, long OnDisk, int Files, int Folders) Count(IEnumerable<string> folders, CancellationToken stop, Action<long, long, int, int>? progress = null)
    {
        long bytes = 0, onDisk = 0, last = Environment.TickCount64;
        int files = 0, subfolders = 0;
        foreach (string folder in folders)
        {
            long cluster = Cluster(folder);
            try
            {
                foreach (FileSystemInfo info in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }))
                {
                    if (stop.IsCancellationRequested) return (bytes, onDisk, files, subfolders);
                    if (info is FileInfo f)
                    {
                        files++;
                        bytes += f.Length;
                        onDisk += (f.Length + cluster - 1) / cluster * cluster;
                    }
                    else subfolders++;
                    // As Windows' counts up while it reads, five times a second.
                    if (progress != null && Environment.TickCount64 - last > 200)
                    {
                        last = Environment.TickCount64;
                        progress(bytes, onDisk, files, subfolders);
                    }
                }
            }
            catch (Exception) { }
        }
        return (bytes, onDisk, files, subfolders);
    }

    /// <summary>A file's size on the disk: what it takes in whole clusters (less, compressed).</summary>
    public static long SizeOnDisk(string path, long size)
    {
        long cluster = Cluster(path);
        uint high = 0;
        uint low = GetCompressedFileSizeW(path, ref high);
        long taken = low == uint.MaxValue && Marshal.GetLastWin32Error() != 0 ? size : (long)high << 32 | low;
        return (taken + cluster - 1) / cluster * cluster;
    }

    private static readonly Dictionary<string, long> Clusters = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The cluster size of the drive a path is on (4 KB on most).</summary>
    private static long Cluster(string path)
    {
        string root = System.IO.Path.GetPathRoot(path) ?? "";
        lock (Clusters)
            if (Clusters.TryGetValue(root, out long known)) return known;
        long cluster = GetDiskFreeSpaceW(root, out uint sectors, out uint bytes, out _, out _) && sectors * bytes > 0 ? (long)sectors * bytes : 4096;
        lock (Clusters) Clusters[root] = cluster;
        return cluster;
    }

    /// <summary>The app a kind of file opens with, by its name ("Notepad") and program (for its icon).</summary>
    private static (string? App, string? Exe) OpensWith(string ext)
    {
        string? Ask(uint what)
        {
            uint length = 512;
            char[] buffer = new char[length];
            // ASSOCF_NOTRUNCATE | ASSOCF_INIT_IGNOREUNKNOWN
            return AssocQueryStringW(0x20 | 0x400, what, ext, null, buffer, ref length) == 0 && length > 1 ? new string(buffer, 0, (int)length - 1) : null;
        }
        // ASSOCSTR_FRIENDLYAPPNAME, ASSOCSTR_EXECUTABLE
        return (Ask(4), Ask(2));
    }

    private const string Zone = ":Zone.Identifier";

    /// <summary>Downloaded, and so blocked by Windows until unblocked (its Zone.Identifier stream).</summary>
    public static bool IsBlocked(string path) => GetFileAttributesW(path + Zone) != uint.MaxValue;

    /// <summary>Unblock, as the General tab's check box does: the mark is deleted.</summary>
    public static bool Unblock(string path) => DeleteFileW(path + Zone);

    /// <summary>A date and time as Windows' Properties write them: the long date and the time with seconds.</summary>
    public static unsafe string LongWhen(DateTime t)
    {
        if (t == default) return "";
        SystemTime s = new()
        {
            Year = (ushort)t.Year, Month = (ushort)t.Month, Day = (ushort)t.Day, DayOfWeek = (ushort)t.DayOfWeek,
            Hour = (ushort)t.Hour, Minute = (ushort)t.Minute, Second = (ushort)t.Second,
        };
        char* buffer = stackalloc char[128];
        int date = GetDateFormatEx(null, 2 /* DATE_LONGDATE */, &s, null, buffer, 128, null);
        string day = date > 1 ? new string(buffer, 0, date - 1) : t.ToString("yyyy-MM-dd");
        int time = GetTimeFormatEx(null, 0, &s, null, buffer, 128);
        return time > 1 ? day + ", " + new string(buffer, 0, time - 1) : day + t.ToString(", HH:mm:ss");
    }

    /// <summary>A size as Windows' Properties write it: "1.23 KB (1,264 bytes)".</summary>
    public static string LongBytes(long size, string bytesWord) =>
        $"{Search.PcFolder.Bytes(size)} ({string.Format(bytesWord, size.ToString("N0"))})";

    // The Details tab.

    /// <summary>One line of the Details tab: a heading (Description, Origin, Image…), or a property and its value.</summary>
    internal sealed record Detail(string Name, string Value, bool Heading);

    private static readonly Native.PropertyKey FullDetails = new() { Fmtid = new Guid("C9944A21-A406-48FE-8225-AEC7E24C211B"), Pid = 2 };
    private static readonly Guid IidPropertyDescription = new("6f79d558-3e96-4549-a1d1-7d75d2288814");

    /// <summary>
    /// The file's properties as Windows' Details tab lists them for its kind (its "full details" list), in Windows'
    /// words and formats, under their headings; empty ones and empty headings left out. Runs on the shell thread.
    /// </summary>
    public static List<Detail> Details(string path)
    {
        List<Detail> lines = new();
        Guid iid = Native.IidShellItem2;
        if (SHCreateItemFromParsingName(path, 0, ref iid, out nint pointer) != 0) return lines;
        Native.IShellItem2 item = (Native.IShellItem2)Com.Wrap(pointer);
        nint value = Marshal.AllocCoTaskMem(32);
        try
        {
            Native.PropertyKey listKey = FullDetails;
            if (item.GetString(ref listKey, out nint listText) != 0 || listText == 0) return lines;
            string list = Marshal.PtrToStringUni(listText) ?? "";
            Marshal.FreeCoTaskMem(listText);
            if (list.StartsWith("prop:", StringComparison.OrdinalIgnoreCase)) list = list[5..];
            Detail? heading = null;
            foreach (string raw in list.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                // Flags written before a name ("*System.Size") only say how Explorer edits it.
                string name = raw.TrimStart('*', '~', '#', '$', '^');
                if (PSGetPropertyKeyFromName(name, out Native.PropertyKey key) != 0) continue;
                string label = DisplayName(ref key) ?? "";
                if (name.StartsWith("System.PropGroup.", StringComparison.OrdinalIgnoreCase))
                {
                    heading = new Detail(label, "", true);
                    continue;
                }
                if (label.Length == 0) continue;
                for (int i = 0; i < 32; i++) Marshal.WriteByte(value, i, 0);
                if (item.GetProperty(ref key, value) != 0) continue;
                string shown = "";
                if (PSFormatForDisplayAlloc(ref key, value, 0, out nint text) == 0 && text != 0)
                {
                    shown = Marshal.PtrToStringUni(text) ?? "";
                    Marshal.FreeCoTaskMem(text);
                }
                PropVariantClear(value);
                // Windows' own text has invisible direction marks around numbers.
                shown = new string(shown.Where(c => c is not ('‎' or '‏' or '‪' or '‬')).ToArray()).Trim();
                if (shown.Length == 0) continue;
                if (heading != null)
                {
                    lines.Add(heading);
                    heading = null;
                }
                lines.Add(new Detail(label, shown, false));
            }
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"details: {e.Message}");
        }
        finally
        {
            Marshal.FreeCoTaskMem(value);
            Com.Release(item);
        }
        return lines;
    }

    /// <summary>A property's name as Windows shows it ("Date taken", "拍摄日期").</summary>
    private static string? DisplayName(ref Native.PropertyKey key)
    {
        Guid iid = IidPropertyDescription;
        if (PSGetPropertyDescription(ref key, ref iid, out nint pointer) != 0 || pointer == 0) return null;
        IPropertyDescription description = (IPropertyDescription)Com.Wrap(pointer);
        try
        {
            if (description.GetDisplayName(out nint text) != 0 || text == 0) return null;
            string name = Marshal.PtrToStringUni(text) ?? "";
            Marshal.FreeCoTaskMem(text);
            return name;
        }
        finally
        {
            Com.Release(description);
        }
    }

    [GeneratedComInterface, Guid("6f79d558-3e96-4549-a1d1-7d75d2288814")]
    internal partial interface IPropertyDescription
    {
        [PreserveSig] int GetPropertyKey(out Native.PropertyKey key);
        [PreserveSig] int GetCanonicalName(out nint name);
        [PreserveSig] int GetPropertyType(out ushort type);
        [PreserveSig] int GetDisplayName(out nint name);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, ref Guid iid, out nint item);

    [LibraryImport("propsys.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PSGetPropertyKeyFromName(string name, out Native.PropertyKey key);

    [LibraryImport("propsys.dll")]
    private static partial int PSGetPropertyDescription(ref Native.PropertyKey key, ref Guid iid, out nint description);

    [LibraryImport("propsys.dll")]
    private static partial int PSFormatForDisplayAlloc(ref Native.PropertyKey key, nint value, int flags, out nint text);

    [LibraryImport("ole32.dll")]
    private static partial int PropVariantClear(nint value);

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryStringW(uint flags, uint what, string assoc, string? extra, [Out] char[] buffer, ref uint length);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetCompressedFileSizeW(string path, ref uint high);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceW(string root, out uint sectorsPerCluster, out uint bytesPerSector, out uint freeClusters, out uint clusters);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFileAttributesW(string path);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteFileW(string path);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetDateFormatEx(string? locale, uint flags, SystemTime* time, string? format, char* buffer, int length, string? calendar);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetTimeFormatEx(string? locale, uint flags, SystemTime* time, string? format, char* buffer, int length);
}
