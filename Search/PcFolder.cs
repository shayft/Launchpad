using System.Runtime.InteropServices;

namespace Launchpad.Search;

/// <summary>One item of a folder from the PC, as Explorer's Details view lists it.</summary>
internal sealed record PcEntry(string Name, string FullPath, bool IsFolder, DateTime Modified, long Size)
{
    public string Folder => Path.GetDirectoryName(FullPath) ?? "";
}

/// <summary>The column a PC folder's list is sorted by.</summary>
internal enum PcSort { Name, Date, Type, Size }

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
    /// What a folder holds, hidden and system items left out as Explorer does by default. Throws
    /// <see cref="UnauthorizedAccessException"/> when the folder refuses, <see cref="DirectoryNotFoundException"/>
    /// when it is gone; an item that can't be read is left out.
    /// </summary>
    public static List<PcEntry> Read(string folder, int most = Most)
    {
        EnumerationOptions options = new()
        {
            // Only the folder itself is read, so this is about it: a refusal is said, not hidden.
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
        };
        List<PcEntry> list = new();
        foreach (FileSystemInfo info in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
        {
            try
            {
                list.Add(new PcEntry(info.Name, info.FullName, info is DirectoryInfo, info.LastWriteTime, info is FileInfo file ? file.Length : 0));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (list.Count > most) list = list.OrderByDescending(e => e.Modified).Take(most).ToList();
        return list;
    }

    /// <summary>Explorer's first order: Downloads newest first in date groups, other folders by name.</summary>
    public static (PcSort By, bool Descending) Usual(string folder) =>
        IsDownloads(folder) ? (PcSort.Date, true) : (PcSort.Name, false);

    public static bool IsDownloads(string folder) =>
        string.Equals(folder.TrimEnd('\\'), Ranker.DownloadsFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The rows in order. Folders come before files, as Explorer lists them. Sorted by date in Downloads,
    /// the items are in Explorer's date groups (Today, Yesterday, Earlier this week…), each with its line.
    /// </summary>
    public static List<PcRowData> Rows(IEnumerable<PcEntry> entries, PcSort by, bool descending, Func<PcEntry, string> type, bool groups, DateTime now)
    {
        List<PcEntry> list = entries.ToList();
        Comparison<PcEntry> compare = by switch
        {
            PcSort.Date => (a, b) => a.Modified.CompareTo(b.Modified),
            PcSort.Type => (a, b) => Then(Logical(type(a), type(b)), a, b),
            PcSort.Size => (a, b) => Then(a.Size.CompareTo(b.Size), a, b),
            _ => (a, b) => Logical(a.Name, b.Name),
        };
        DayOfWeek first = FirstDayOfWeek();
        bool grouped = groups && by == PcSort.Date;
        list.Sort((a, b) =>
        {
            if (grouped)
            {
                int ga = GroupRank(a.Modified, now, first), gb = GroupRank(b.Modified, now, first);
                if (ga != gb) return descending ? ga.CompareTo(gb) : gb.CompareTo(ga);
            }
            if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
            return descending ? compare(b, a) : compare(a, b);
        });
        List<PcRowData> rows = new(list.Count + 8);
        string? group = null;
        foreach (PcEntry e in list)
        {
            if (grouped && Group(e.Modified, now, first) is var g && g != group)
            {
                rows.Add(new PcRowData(g, null));
                group = g;
            }
            rows.Add(new PcRowData(null, e));
        }
        return rows;

        static int Then(int first, PcEntry a, PcEntry b) => first != 0 ? first : Logical(a.Name, b.Name);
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

    /// <summary>A date and time in Windows' own short format, as Explorer writes them ("2026/12/10 0:07").</summary>
    public static unsafe string When(DateTime t)
    {
        SystemTime s = new()
        {
            Year = (ushort)t.Year, Month = (ushort)t.Month, Day = (ushort)t.Day, DayOfWeek = (ushort)t.DayOfWeek,
            Hour = (ushort)t.Hour, Minute = (ushort)t.Minute, Second = (ushort)t.Second,
        };
        char* buffer = stackalloc char[128];
        int date = GetDateFormatEx(null, 1 /* DATE_SHORTDATE */, &s, null, buffer, 128, null);
        string day = date > 1 ? new string(buffer, 0, date - 1) : t.ToString("yyyy-MM-dd");
        int time = GetTimeFormatEx(null, 2 /* TIME_NOSECONDS */, &s, null, buffer, 128);
        return time > 1 ? day + " " + new string(buffer, 0, time - 1) : day + t.ToString(" HH:mm");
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

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetDateFormatEx(string? locale, uint flags, SystemTime* time, string? format, char* buffer, int length, string? calendar);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetTimeFormatEx(string? locale, uint flags, SystemTime* time, string? format, char* buffer, int length);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetLocaleInfoEx(string? locale, uint type, char* buffer, int length);
}
