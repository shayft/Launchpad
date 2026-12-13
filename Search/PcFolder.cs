using System.IO.Enumeration;
using System.Runtime.InteropServices;

namespace Launchpad.Search;

/// <summary>
/// One item of a folder from the PC, as Explorer's Details view lists it. A drive (This PC's list) has its free space
/// in <see cref="Free"/> and Windows' word for its kind ("Local Disk") in <see cref="Kind"/>.
/// </summary>
internal sealed record PcEntry(string Name, string FullPath, bool IsFolder, DateTime Modified, long Size, DateTime Created = default, long Free = -1, string? Kind = null, bool Hidden = false)
{
    public string Folder => Path.GetDirectoryName(FullPath.TrimEnd('\\')) ?? "";
    public bool IsDrive => Free >= 0;
}

/// <summary>The column a PC folder's list is sorted by.</summary>
internal enum PcSort { Name, Date, Type, Size, Created }

/// <summary>What a PC folder's rows are grouped by, as Explorer's Group by.</summary>
internal enum PcGroup { None, Date, Type, Size, Name }

/// <summary>A row of a PC folder's list: a date group's line, or an item.</summary>
internal readonly record struct PcRowData(string? Group, PcEntry? Entry);

/// <summary>
/// A folder from the PC shown inside Launchpad the way Explorer's Details view shows it (Gu, 10 Dec 2026:
/// "use the same way as explorer displays folders and files"): its items with Windows' small icons, names,
/// dates, type names and sizes, in Explorer's orders. Dates, sizes and names are compared and written by
/// Windows itself, as Launchpad is built without .NET's own language data.
/// </summary>
internal static partial class PcFolder
{
    /// <summary>The most items listed: the newest, if a folder holds more (the corner button opens the rest in Explorer).</summary>
    public const int Most = 1000;

    /// <summary>
    /// What a folder holds, as Explorer shows it by default: hidden items left out, and with them Windows' own (hidden
    /// and system both). Throws <see cref="UnauthorizedAccessException"/> when the folder refuses,
    /// <see cref="DirectoryNotFoundException"/> when it is gone; an item that can't be read is left out.
    /// </summary>
    public static List<PcEntry> Read(string folder, int most = Most, bool hidden = false)
    {
        EnumerationOptions options = new()
        {
            // Only the folder itself is read, so this is about it: a refusal is said, not hidden.
            IgnoreInaccessible = false,
            AttributesToSkip = hidden ? default : FileAttributes.Hidden,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
        };
        // Each item straight from what Windows lists, with no FileInfo or DirectoryInfo made for it on the way.
        List<PcEntry> list = new FileSystemEnumerable<PcEntry>(folder, (ref FileSystemEntry e) => new PcEntry(e.FileName.ToString(), e.ToFullPath(),
            e.IsDirectory, e.LastWriteTimeUtc.LocalDateTime, e.IsDirectory ? 0 : e.Length, e.CreationTimeUtc.LocalDateTime, Hidden: (e.Attributes & FileAttributes.Hidden) != 0), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => Shows(e.Attributes, hidden),
        }.ToList();
        return list.Count > most ? list.OrderByDescending(e => e.Modified).Take(most).ToList() : list;
    }

    /// <summary>
    /// Whether Explorer shows an item with these attributes: not a hidden one unless hidden items are shown, and never
    /// one both hidden and system (Windows' own, kept hidden by "Hide protected operating system files"). A system item
    /// that isn't hidden shows, as C:\Windows\Fonts does: they were all left out until 13 Dec 2026.
    /// </summary>
    public static bool Shows(FileAttributes attributes, bool hidden)
    {
        if ((attributes & FileAttributes.Hidden) == 0) return true;
        return hidden && (attributes & FileAttributes.System) == 0;
    }

    /// <summary>Explorer's first order: Downloads newest first in date groups, other folders by name.</summary>
    public static (PcSort By, bool Descending) Usual(string folder) =>
        IsDownloads(folder) ? (PcSort.Date, true) : (PcSort.Name, false);

    /// <summary>Explorer's first grouping: Downloads by date, other folders none.</summary>
    public static PcGroup UsualGroup(string folder) => IsDownloads(folder) ? PcGroup.Date : PcGroup.None;

    /// <summary>
    /// This PC's drives, as Explorer lists them: "Local Disk (C:)" (or the drive's own name), its kind, its size and
    /// what is free. A drive that isn't ready (an empty card reader) is listed without sizes.
    /// </summary>
    public static List<PcEntry> Drives(Func<string, string> kindOf)
    {
        List<PcEntry> list = new();
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            try
            {
                string root = d.Name;
                string letter = root.TrimEnd('\\');
                string kind = kindOf(root);
                bool ready = d.IsReady;
                string label = ready && d.VolumeLabel.Length > 0 ? d.VolumeLabel : kind;
                list.Add(new PcEntry($"{label} ({letter})", root, true, default, ready ? d.TotalSize : 0, Free: ready ? d.AvailableFreeSpace : 0, Kind: kind));
            }
            catch (Exception) { }
        }
        return list;
    }

    /// <summary>A size as Explorer writes a drive's ("476 GB").</summary>
    public static unsafe string Bytes(long size)
    {
        char* buffer = stackalloc char[64];
        return StrFormatByteSizeW(size, buffer, 64) != null ? new string(buffer) : $"{size / 1073741824.0:0.#} GB";
    }

    public static bool IsDownloads(string folder) =>
        string.Equals(folder.TrimEnd('\\'), Ranker.DownloadsFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The rows in order. Folders come before files, as Explorer lists them. Sorted by date in Downloads,
    /// the items are in Explorer's date groups (Today, Yesterday, Earlier this week…), each with its line.
    /// </summary>
    public static List<PcRowData> Rows(IEnumerable<PcEntry> entries, PcSort by, bool descending, Func<PcEntry, string> type, bool groups, DateTime now) =>
        Rows(entries, by, descending, type, groups && by == PcSort.Date ? PcGroup.Date : PcGroup.None, now);

    /// <summary>
    /// The rows in order, folders before files as Explorer lists them, in groups when asked: by date (Today, Yesterday,
    /// Earlier this week…), by type, by size (Tiny, Small, Medium…) or by name (A – H, I – P, Q – Z…), each with its line.
    /// A group's place follows the order (newest first, the largest first…). Grouped by date, the rows are sorted by date
    /// within their group only when sorted by date: as in Explorer, groups and order are chosen apart.
    /// </summary>
    public static List<PcRowData> Rows(IEnumerable<PcEntry> entries, PcSort by, bool descending, Func<PcEntry, string> type, PcGroup groupBy, DateTime now)
    {
        PcEntry[] items = entries.ToArray();
        // Each item's type and group (a rank, its place among the groups, and a word key) worked out once: the sort below
        // compares every item about twenty times. It sorts the items' places, so it can read them by place.
        string[] types = by == PcSort.Type || groupBy == PcGroup.Type ? Array.ConvertAll(items, e => type(e)) : [];
        DayOfWeek first = FirstDayOfWeek();
        bool grouped = groupBy != PcGroup.None;
        (int Rank, string Key)[] groups = new (int, string)[grouped ? items.Length : 0];
        for (int i = 0; i < groups.Length; i++)
            groups[i] = groupBy switch
            {
                PcGroup.Date => DateGroup(items[i].Modified),
                PcGroup.Size => SizeGroup(items[i]),
                PcGroup.Name => NameGroup(items[i].Name),
                _ => (0, "=" + types[i]),
            };
        Comparison<int> compare = by switch
        {
            PcSort.Date => (a, b) => items[a].Modified.CompareTo(items[b].Modified),
            PcSort.Created => (a, b) => items[a].Created.CompareTo(items[b].Created),
            PcSort.Type => (a, b) => Then(Logical(types[a], types[b]), a, b),
            PcSort.Size => (a, b) => Then(items[a].Size.CompareTo(items[b].Size), a, b),
            _ => (a, b) => Logical(items[a].Name, items[b].Name),
        };
        // A date group's rank counts from the newest; the others' from the smallest or A.
        bool newestFirst = groupBy == PcGroup.Date;
        int[] order = Enumerable.Range(0, items.Length).ToArray();
        Array.Sort(order, (a, b) =>
        {
            if (grouped)
            {
                int g = groupBy == PcGroup.Type ? Logical(groups[a].Key, groups[b].Key) : groups[a].Rank.CompareTo(groups[b].Rank);
                if (newestFirst) g = -g;
                if (g != 0) return descending ? -g : g;
            }
            if (items[a].IsFolder != items[b].IsFolder) return items[a].IsFolder ? -1 : 1;
            return descending ? compare(b, a) : compare(a, b);
        });
        List<PcRowData> rows = new(items.Length + 8);
        string? group = null;
        foreach (int i in order)
        {
            if (grouped && groups[i].Key != group) rows.Add(new PcRowData(group = groups[i].Key, null));
            rows.Add(new PcRowData(null, items[i]));
        }
        return rows;

        int Then(int byFirst, int a, int b) => byFirst != 0 ? byFirst : Logical(items[a].Name, items[b].Name);
        (int, string) DateGroup(DateTime t)
        {
            int rank = GroupRank(t, now, first);
            return (rank, Groups[rank]);
        }
    }

    /// <summary>
    /// The row the keys move to from <paramref name="current"/> (-1: none yet) by <paramref name="step"/> rows (Up -1,
    /// Page Down a page, Home minus all of them), passing over group lines in the way it moves. Past either end it
    /// stops at the nearest item, so Home lands on the first item under the first group's line. -1 when no row is an item.
    /// </summary>
    public static int Step(IReadOnlyList<PcRowData> rows, int current, int step)
    {
        if (rows.Count == 0) return -1;
        int at = current >= 0 && current < rows.Count ? current : step > 0 ? -1 : rows.Count;
        int target = Math.Clamp(at + step, 0, rows.Count - 1);
        int dir = step >= 0 ? 1 : -1;
        int found = Scan(target, dir);
        return found >= 0 ? found : Scan(target, -dir);

        int Scan(int from, int way)
        {
            for (int i = from; i >= 0 && i < rows.Count; i += way)
                if (rows[i].Entry != null) return i;
            return -1;
        }
    }

    /// <summary>Explorer's size groups: folders, Empty, Tiny (under 16 KB), Small (1 MB), Medium (128 MB), Large (1 GB), Huge (4 GB), Gigantic.</summary>
    private static (int, string) SizeGroup(PcEntry e)
    {
        if (e.IsFolder) return (-1, "FolderColumn");
        long s = e.Size;
        return s == 0 ? (0, "SizeEmpty") : s < 16 << 10 ? (1, "SizeTiny") : s < 1 << 20 ? (2, "SizeSmall") : s < 128L << 20 ? (3, "SizeMedium")
            : s < 1L << 30 ? (4, "SizeLarge") : s < 4L << 30 ? (5, "SizeHuge") : (6, "SizeGigantic");
    }

    /// <summary>Explorer's name groups: 0 – 9, A – H, I – P, Q – Z, and the rest (other scripts, Chinese) last.</summary>
    private static (int, string) NameGroup(string name)
    {
        char c = name.Length > 0 ? char.ToUpperInvariant(name[0]) : ' ';
        return c is >= '0' and <= '9' ? (0, "=0 – 9") : c is >= 'A' and <= 'H' ? (1, "=A – H") : c is >= 'I' and <= 'P' ? (2, "=I – P") : c is >= 'Q' and <= 'Z' ? (3, "=Q – Z") : (4, "NameOther");
    }

    /// <summary>Explorer's date groups, newest first, by the words' keys (see AppStrings).</summary>
    public static readonly string[] Groups = { "Today", "Yesterday", "EarlierThisWeek", "LastWeek", "EarlierThisMonth", "LastMonth", "EarlierThisYear", "LongAgo" };

    public static string Group(DateTime t, DateTime now, DayOfWeek firstDay) => Groups[GroupRank(t, now, firstDay)];

    private static int GroupRank(DateTime t, DateTime now, DayOfWeek firstDay)
    {
        DateTime today = now.Date;
        // A date to come (a clock put back) counts as today, as nothing else fits it.
        if (t >= today) return 0;
        if (t >= today.AddDays(-1)) return 1;
        DateTime week = today.AddDays(-(((int)today.DayOfWeek - (int)firstDay + 7) % 7));
        if (t >= week) return 2;
        if (t >= week.AddDays(-7)) return 3;
        DateTime month = new(today.Year, today.Month, 1);
        if (t >= month) return 4;
        if (t >= month.AddMonths(-1)) return 5;
        if (t >= new DateTime(today.Year, 1, 1)) return 6;
        return 7;
    }

    /// <summary>Explorer's "Hide extensions for known file types", from Windows' settings (on unless turned off).</summary>
    public static bool HidesExtensions()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return key?.GetValue("HideFileExt") is not int hide || hide != 0;
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>A kind of file Windows knows (it has an entry of its own), whose extension Explorer then hides when told to.</summary>
    public static bool Known(string extension)
    {
        if (extension.Length < 2) return false;
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(extension);
            return key != null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The name as Explorer shows it: a shortcut's never has its extension (.lnk, .url), and a known kind's
    /// loses it when Explorer hides known extensions. Folders and names that are all extension (".gitignore") keep theirs.
    /// </summary>
    public static string Shown(PcEntry e, bool hideKnown, Func<string, bool> known)
    {
        if (e.IsFolder) return e.Name;
        string ext = Path.GetExtension(e.Name);
        if (ext.Length == 0 || ext.Length == e.Name.Length) return e.Name;
        bool always = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase) || ext.Equals(".pif", StringComparison.OrdinalIgnoreCase);
        return always || hideKnown && known(ext) ? e.Name[..^ext.Length] : e.Name;
    }

    /// <summary>Names compared as Explorer compares them: numbers by their value, so "2" comes before "10".</summary>
    public static int Logical(string a, string b) => StrCmpLogicalW(a, b);

    /// <summary>
    /// A date and time in Windows' own short format, as Explorer writes them ("2026/12/10 0:07"); <paramref name="full"/>,
    /// as Windows' Properties write them: the long date and the time with seconds.
    /// </summary>
    public static unsafe string When(DateTime t, bool full = false)
    {
        SystemTime s = new()
        {
            Year = (ushort)t.Year, Month = (ushort)t.Month, Day = (ushort)t.Day, DayOfWeek = (ushort)t.DayOfWeek,
            Hour = (ushort)t.Hour, Minute = (ushort)t.Minute, Second = (ushort)t.Second,
        };
        char* buffer = stackalloc char[128];
        // DATE_LONGDATE or DATE_SHORTDATE; TIME_NOSECONDS when short.
        int date = GetDateFormatEx(null, full ? 2u : 1u, &s, null, buffer, 128, null);
        string day = date > 1 ? new string(buffer, 0, date - 1) : t.ToString("yyyy-MM-dd");
        int time = GetTimeFormatEx(null, full ? 0u : 2u, &s, null, buffer, 128);
        return time > 1 ? day + (full ? ", " : " ") + new string(buffer, 0, time - 1) : day + t.ToString(full ? ", HH:mm:ss" : " HH:mm");
    }

    /// <summary>A size as Explorer's Size column writes it: kilobytes, rounded up ("1 KB", "5,120 KB"). Empty for a folder.</summary>
    public static unsafe string SizeText(PcEntry e)
    {
        if (e.IsFolder) return "";
        char* buffer = stackalloc char[64];
        return StrFormatKBSizeW(e.Size, buffer, 64) != null ? new string(buffer) : $"{Math.Max(1, (e.Size + 1023) / 1024)} KB";
    }

    /// <summary>The first day of Windows' week, from its region settings (Monday here).</summary>
    public static unsafe DayOfWeek FirstDayOfWeek()
    {
        char* buffer = stackalloc char[8];
        // LOCALE_IFIRSTDAYOFWEEK: "0" is Monday, "6" Sunday.
        if (GetLocaleInfoEx(null, 0x100C, buffer, 8) > 1 && buffer[0] is >= '0' and <= '6') return (DayOfWeek)((buffer[0] - '0' + 1) % 7);
        return DayOfWeek.Monday;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int StrCmpLogicalW(string a, string b);

    [LibraryImport("shlwapi.dll")]
    private static unsafe partial char* StrFormatKBSizeW(long size, char* buffer, uint length);

    [LibraryImport("shlwapi.dll")]
    private static unsafe partial char* StrFormatByteSizeW(long size, char* buffer, uint length);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetDateFormatEx(string? locale, uint flags, SystemTime* time, string? format, char* buffer, int length, string? calendar);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetTimeFormatEx(string? locale, uint flags, SystemTime* time, string? format, char* buffer, int length);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetLocaleInfoEx(string? locale, uint type, char* buffer, int length);
}
