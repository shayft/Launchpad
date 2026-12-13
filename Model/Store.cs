using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Launchpad.Model;

/// <summary>Where every item sits: pages of ids, folders, hidden and removed apps and the user's own names and icons. Saved as layout.json.</summary>
public sealed class LayoutData
{
    public int Version { get; set; } = 1;
    /// <summary>"roomy", "standard" or "dense".</summary>
    public string Grid { get; set; } = "standard";
    public List<List<string>> Pages { get; set; } = new();
    public Dictionary<string, FolderData> Folders { get; set; } = new();
    public List<string> Hidden { get; set; } = new();
    /// <summary>Apps removed from the Launchpad for good, so they aren't added again as new.</summary>
    public List<string> Removed { get; set; } = new();
    public Dictionary<string, CustomData> Custom { get; set; } = new();
    /// <summary>Where apps were that Windows no longer has: one that returns within 30 days goes back there.</summary>
    public Dictionary<string, GonePlace> Gone { get; set; } = new();
    /// <summary>Apps installed while the Launchpad was in use, until first opened: a blue dot before the name, as on macOS.</summary>
    public List<string> New { get; set; } = new();
    /// <summary>How each folder from the PC opened in Launchpad was last sorted, by its path in lower case: "name", "date", "type" or "size", with "-" for the other way ("date-").</summary>
    public Dictionary<string, string> Sorts { get; set; } = new();
    /// <summary>What each such folder's rows were last grouped by, the same way: "date", "type", "size", "name" or "none".</summary>
    public Dictionary<string, string> Groups { get; set; } = new();
    /// <summary>The folders pinned to a PC folder's left pane, in their order (Gu, 12 Dec 2026), or null for Explorer's own (Desktop to Videos).</summary>
    public List<string>? Sidebar { get; set; }
    /// <summary>Only in an exported file: the icon editor's own pictures as text, by the name the layout gives them, so they come along to another PC.</summary>
    public Dictionary<string, string>? Pictures { get; set; }
}

/// <summary>An app's place when it left, and its own name and look.</summary>
public sealed class GonePlace
{
    /// <summary>When it left (Unix milliseconds).</summary>
    public long Time { get; set; }
    /// <summary>Its page and its place on it, or its folder's.</summary>
    public int Page { get; set; } = -1;
    public int Index { get; set; }
    /// <summary>The items before and after it (or its folder) on the page, nearest first, as far as the first that stayed.</summary>
    public List<string> Prev { get; set; } = new();
    public List<string> Next { get; set; } = new();
    public string? Folder { get; set; }
    public string? FolderName { get; set; }
    public int FolderIndex { get; set; }
    /// <summary>Another item of its folder.</summary>
    public string? Partner { get; set; }
    /// <summary>Its folder gave way when it left.</summary>
    public bool Remake { get; set; }
    public bool Hidden { get; set; }
    public CustomData? Custom { get; set; }
}

public sealed class FolderData
{
    public string Name { get; set; } = "Folder";
    public List<string> Items { get; set; } = new();
}

public sealed class CustomData
{
    public string? Name { get; set; }
    public string? Icon { get; set; }
    /// <summary>The icon editor's adjustments, or null for the icon as Launchpad draws it.</summary>
    public IconLook? Look { get; set; }
}

/// <summary>One icon's own adjustments from the icon editor.</summary>
public sealed class IconLook
{
    public const double MinScale = 0.5, MaxScale = 1.5, MaxShift = 0.3;

    /// <summary>The picture's size, times the size Launchpad gives it on its plate.</summary>
    public double Scale { get; set; } = 1;
    /// <summary>How far the picture is moved right and down, as a share of the plate's side.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>The plate's colour as 0xRRGGBB, or null for the one Launchpad chose from the icon.</summary>
    public uint? Plate { get; set; }
    /// <summary>A gradient's second colour, or null for one colour.</summary>
    public uint? Plate2 { get; set; }
    /// <summary>Which way the gradient runs, in degrees as in CSS: 0 bottom to top, 90 left to right, 180 top to bottom.</summary>
    public double Angle { get; set; } = 180;

    [JsonIgnore]
    public bool IsUsual => Math.Abs(Scale - 1) < 0.001 && Math.Abs(X) < 0.001 && Math.Abs(Y) < 0.001 && Plate == null && Plate2 == null;

    public IconLook Copy() => (IconLook)MemberwiseClone();

    /// <summary>A short text that changes whenever the look does, so tiles know to draw again.</summary>
    [JsonIgnore]
    public string Key => $"{Scale:0.###},{X:0.###},{Y:0.###},{Plate},{Plate2},{(Plate2 == null ? 0 : Angle):0}";
}

/// <summary>Launchpad's own settings. The standard ones (theme, language, shortcut) are in the starter's preferences.json.</summary>
public sealed class Settings
{
    /// <summary>"plate" or "plain".</summary>
    public string Icons { get; set; } = "plate";
    /// <summary>"wallpaper" or "glass".</summary>
    public string Background { get; set; } = "wallpaper";
    /// <summary>
    /// The Launchpad window's own theme, "system", "light" or "dark": its new icons and its menus. The Settings
    /// window keeps its own (General → Theme, in preferences.json).
    /// </summary>
    public string Theme { get; set; } = "system";
    public bool CoverTaskbar { get; set; } = true;
    public bool TrayIcon { get; set; } = true;
    /// <summary>This PC search, through Everything. On a first start it is on only when Everything is installed.</summary>
    public bool ThisPc { get; set; } = true;
    /// <summary>The search bar's website guesses, from Chrome's history and bookmarks (Settings → Search, 8 Dec 2026).</summary>
    public bool Websites { get; set; } = true;
    /// <summary>Tapping a key twice opens the search bar (Settings → General): which key is TapKey.</summary>
    public bool AltTwice { get; set; } = true;
    /// <summary>"alt" (Left Alt, Gu's first choice) or "ctrl" (either Ctrl, as Listary has it).</summary>
    public string TapKey { get; set; } = "alt";
    /// <summary>LaunchpadKeys.exe is set up, so Left Alt twice works over programs running as administrator too.</summary>
    public bool AdminWindows { get; set; }
    public List<string> Boost { get; set; } = new();
    public List<string> Skip { get; set; } = new();
    public bool FirstRunDone { get; set; }
    /// <summary>Add to Launchpad in Explorer's right-click menu (Settings → General).</summary>
    public bool ExplorerMenu { get; set; } = true;
    /// <summary>The Start menu entry was made once: from then on it is only kept up to date, and one the user deleted stays deleted.</summary>
    public bool StartMenuMade { get; set; }
    /// <summary>This PC's commands the user took off the taskbar icon's menu (Remove from this list), by key (see Setup.PcCommands): kept off.</summary>
    public List<string> JumpListRemoved { get; set; } = new();

    // How folders from the PC are shown, as Explorer's View menu sets it (Gu, 10 Dec 2026).
    /// <summary>Explorer's compact view: shorter rows.</summary>
    public bool PcCompact { get; set; }
    /// <summary>Hidden items shown.</summary>
    public bool PcHidden { get; set; }
    /// <summary>File name extensions: "explorer" (as Explorer has it), "show" or "hide".</summary>
    public string PcExtensions { get; set; } = "explorer";
    /// <summary>The navigation list on the left and the preview on the right.</summary>
    public bool PcNavigation { get; set; } = true;
    public bool PcPreview { get; set; }
    /// <summary>The columns shown besides Name: "modified", "created", "type", "size", "dimensions", "length".</summary>
    public List<string> PcColumns { get; set; } = new() { "modified", "type", "size" };
}

public sealed class HistoryEntry
{
    /// <summary>The item's id, or a This PC result's full path.</summary>
    public string K { get; set; } = "";
    /// <summary>When it was opened, in Unix milliseconds.</summary>
    public long T { get; set; }
    /// <summary>What had been typed when it was opened; empty when opened from the grid.</summary>
    public string Q { get; set; } = "";
}

/// <summary>
/// The Apps folder as last read, with the pinyin of the Chinese names on the Launchpad (apps.json). The
/// next start makes the window from it, without waiting about a second for Windows to list its apps
/// again, and without loading the pinyin dictionary (40 MB, about 0.2 s). The Apps folder is read again
/// once the window is made (measured 2 Dec 2026; see Faster start under Decisions in the README).
/// </summary>
internal sealed class AppsData
{
    /// <summary>Raise it when the file's meaning changes, or the pinyin library is updated: an older file is then left unread.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; set; }
    public List<AppEntry> Apps { get; set; } = new();
    /// <summary>A name (without a file's extension) and its pinyin, one entry per character, as the pinyin library gives it.</summary>
    public Dictionary<string, string[]> Pinyin { get; set; } = new();
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LayoutData))]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(List<HistoryEntry>))]
[JsonSerializable(typeof(AppsData))]
internal partial class StoreJson : JsonSerializerContext
{
}

/// <summary>Reads and writes Launchpad's files in its data folder. Every file is written whole: to a temp file first, then swapped in.</summary>
internal static class Store
{
    public static string Dir { get; private set; } = "";

    private static string LayoutFile => Path.Combine(Dir, "layout.json");
    private static string BackupDir => Path.Combine(Dir, "backups");
    private static string SettingsFile => Path.Combine(Dir, "settings.json");
    private static string HistoryFile => Path.Combine(Dir, "history.json");
    private static string AppsFile => Path.Combine(Dir, "apps.json");

    public static void Init(string dir)
    {
        Dir = dir;
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(BackupDir);
        // Which result was picked for which text, kept until 2 Dec 2026 for tuning the ranking, which isn't
        // planned any more. It held what was typed, and Clear history left it.
        try
        {
            File.Delete(Path.Combine(dir, "picks.csv"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static bool HasLayout => File.Exists(LayoutFile);

    /// <summary>The saved layout, the newest backup if that can't be read, or null the first time.</summary>
    public static LayoutData? LoadLayout()
    {
        if (TryRead(LayoutFile, StoreJson.Default.LayoutData) is { } layout)
        {
            _savedLayout = JsonSerializer.SerializeToUtf8Bytes(layout, StoreJson.Default.LayoutData);
            return layout;
        }
        foreach (string backup in Backups())
        {
            if (TryRead(backup, StoreJson.Default.LayoutData) is { } restored)
            {
                PersonalApps.ThisApp.Log($"layout unreadable, loaded {Path.GetFileName(backup)}");
                return restored;
            }
        }
        return null;
    }

    /// <summary>Sends a file or folder to the Recycle Bin, quietly. False if Windows couldn't, and then it is left where it was.</summary>
    public static bool Recycle(string file)
    {
        FileOperation op = new()
        {
            Function = 3, // delete
            From = file + "\0\0",
            // Allow undo (the Recycle Bin), no confirmation, silent, no error dialog; but a warning before anything
            // would be deleted for good, as Windows does with what is too large for the Recycle Bin or on a drive
            // without one (4 Dec 2026: it went without a word).
            Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400 | 0x4000,
        };
        return SHFileOperation(ref op) == 0 && !op.Aborted && !File.Exists(file) && !Directory.Exists(file);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref FileOperation op);

    /// <summary>The layout's backups, newest first.</summary>
    public static List<string> Backups() =>
        Directory.Exists(BackupDir) ? Directory.GetFiles(BackupDir, "layout-*.json").OrderByDescending(f => f).ToList() : new();

    private static readonly object LayoutFileLock = new(), PendingLock = new();
    /// <summary>
    /// The newest layout waiting to be written, and the one last written or read, as the file's bytes: written as they
    /// are made, with no text in between (the same holds for every file here).
    /// </summary>
    private static byte[]? _pendingLayout, _savedLayout;
    private static Task _layoutWriter = Task.CompletedTask;

    /// <summary>
    /// Saves the layout off the window thread: the text is made here (well under a millisecond), the
    /// file is written in the background, the newest text winning, and a layout the same as the one
    /// saved isn't written again (each read of the Apps folder saved it). On the window thread, a save
    /// took 3.5 ms, and 40 to 120 ms the first time.
    /// </summary>
    public static void SaveLayoutSoon(LayoutData layout)
    {
        byte[] text = JsonSerializer.SerializeToUtf8Bytes(layout, StoreJson.Default.LayoutData);
        lock (PendingLock)
        {
            if (text.AsSpan().SequenceEqual(_pendingLayout ?? _savedLayout)) return;
            bool idle = _pendingLayout == null;
            _pendingLayout = text;
            if (idle) _layoutWriter = Task.Run(WritePending);
        }
    }

    private static void WritePending()
    {
        while (true)
        {
            byte[]? text;
            lock (PendingLock) text = _pendingLayout;
            if (text == null) return;
            try
            {
                WriteLayout(text, forceBackup: false);
            }
            catch (Exception e)
            {
                // Escaping, it ended this writer with the text still pending, so no later save started one again.
                PersonalApps.ThisApp.Log($"layout not saved: {e.Message}");
            }
            lock (PendingLock)
            {
                _savedLayout = text;
                if (ReferenceEquals(_pendingLayout, text))
                {
                    _pendingLayout = null;
                    return;
                }
            }
        }
    }

    /// <summary>Waits for a layout save still being written (before quitting, or a save that must land now).</summary>
    public static void FlushLayout()
    {
        Task writer;
        lock (PendingLock) writer = _layoutWriter;
        writer.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Saves the layout now, after any save still being written (Reset, Import and Restore, with their backup).</summary>
    public static void SaveLayout(LayoutData layout, bool forceBackup = false)
    {
        FlushLayout();
        byte[] text = JsonSerializer.SerializeToUtf8Bytes(layout, StoreJson.Default.LayoutData);
        WriteLayout(text, forceBackup);
        lock (PendingLock) _savedLayout = text;
    }

    private static void WriteLayout(byte[] text, bool forceBackup)
    {
        lock (LayoutFileLock) WriteLayoutFile(text, forceBackup);
    }

    private static void WriteLayoutFile(byte[] text, bool forceBackup)
    {
        // At most one backup an hour, plus one before Reset, Import and Restore; the last 10 are kept.
        // The hour goes by when the newest backup was made, from its name: a copied file keeps the
        // layout's own last-saved time, which made backups come in pairs minutes apart. A layout the
        // same as the newest backup isn't backed up again.
        List<string> backups = Backups();
        DateTime newest = backups.Count > 0 ? MadeAt(backups[0]) : DateTime.MinValue;
        if (File.Exists(LayoutFile) && (forceBackup || DateTime.Now - newest > TimeSpan.FromHours(1)) && !(backups.Count > 0 && SameFile(LayoutFile, backups[0])))
        {
            try
            {
                File.Copy(LayoutFile, Path.Combine(BackupDir, $"layout-{DateTime.Now:yyyyMMdd-HHmmss}.json"), true);
                foreach (string old in Backups().Skip(10)) File.Delete(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                PersonalApps.ThisApp.Log($"backup: {e.Message}");
            }
        }
        Write(LayoutFile, text);
    }

    /// <summary>When a backup was made: layout-20261121-140327.json → 21 Nov 2026, 14:03:27.</summary>
    private static DateTime MadeAt(string backup)
    {
        string stamp = Path.GetFileNameWithoutExtension(backup).Replace("layout-", "");
        return DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out DateTime when)
            ? when
            : File.GetLastWriteTime(backup);
    }

    private static bool SameFile(string a, string b)
    {
        try
        {
            return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The apps as last read, or null when there is no usable list (the first start, an older file): the Apps folder is read first then.</summary>
    public static AppsData? LoadApps()
    {
        AppsData? data = TryRead(AppsFile, StoreJson.Default.AppsData);
        if (data == null || data.Version != AppsData.CurrentVersion) return null;
        data.Apps = (data.Apps ?? new()).Where(a => !string.IsNullOrWhiteSpace(a?.Parsing) && !string.IsNullOrWhiteSpace(a.Name)).ToList();
        data.Pinyin ??= new();
        if (data.Apps.Count == 0) return null;
        _keptApps = data.Apps;
        _savedApps = _writtenApps = JsonSerializer.SerializeToUtf8Bytes(data, StoreJson.Default.AppsData);
        return data;
    }

    private static readonly object AppsGate = new();
    private static List<AppEntry>? _keptApps;
    /// <summary>The newest apps.json, and the one last written: a write always takes the newest.</summary>
    private static byte[]? _savedApps, _writtenApps;

    /// <summary>Keeps the apps just read, when they or the pinyin differ from the file. Written on the shell thread, off the window's.</summary>
    public static void SaveApps(List<AppEntry> apps, Dictionary<string, string[]> pinyin, bool now = false)
    {
        byte[] text = JsonSerializer.SerializeToUtf8Bytes(new AppsData { Version = AppsData.CurrentVersion, Apps = apps, Pinyin = pinyin }, StoreJson.Default.AppsData);
        lock (AppsGate)
        {
            _keptApps = apps;
            if (text.AsSpan().SequenceEqual(_savedApps)) return;
            _savedApps = text;
        }
        if (now) WriteApps();
        else ShellThread.Post(WriteApps);
    }

    /// <summary>On quitting: the pinyin of names changed since the last read is kept too, with the apps last kept.</summary>
    public static void FlushApps(Dictionary<string, string[]> pinyin)
    {
        List<AppEntry>? apps;
        lock (AppsGate) apps = _keptApps;
        if (apps != null) SaveApps(apps, pinyin, now: true);
    }

    private static void WriteApps()
    {
        lock (AppsGate)
        {
            if (_savedApps == null || _savedApps.AsSpan().SequenceEqual(_writtenApps)) return;
            Write(AppsFile, _savedApps);
            _writtenApps = _savedApps;
        }
    }

    public static Settings LoadSettings() => LoadSettings(out _);

    /// <summary>The settings, and whether they were read: false when the file is missing or damaged, and the usual ones are given.</summary>
    public static Settings LoadSettings(out bool read)
    {
        Settings? settings = TryRead(SettingsFile, StoreJson.Default.Settings);
        read = settings != null;
        return settings ?? new Settings();
    }

    public static void SaveSettings(Settings settings) => Write(SettingsFile, JsonSerializer.SerializeToUtf8Bytes(settings, StoreJson.Default.Settings));

    public static List<HistoryEntry> LoadHistory() => TryRead(HistoryFile, StoreJson.Default.ListHistoryEntry) ?? new();

    private static readonly object HistoryLock = new();
    private static List<HistoryEntry>? _pendingHistory;
    private static Task _historyWriter = Task.CompletedTask;

    /// <summary>
    /// Saves the search history off the window thread, one write at a time, the newest list winning;
    /// Clear goes the same way. Each open wrote on a task of its own, so an older write could finish
    /// after a newer one or after Clear, and cleared history came back (a review's finding, 26 Nov 2026).
    /// The list must not change after it is handed over.
    /// </summary>
    public static void SaveHistory(List<HistoryEntry> history)
    {
        lock (HistoryLock)
        {
            bool idle = _pendingHistory == null;
            _pendingHistory = history;
            if (idle) _historyWriter = Task.Run(WritePendingHistory);
        }
    }

    private static void WritePendingHistory()
    {
        while (true)
        {
            List<HistoryEntry>? history;
            lock (HistoryLock) history = _pendingHistory;
            if (history == null) return;
            try
            {
                Write(HistoryFile, JsonSerializer.SerializeToUtf8Bytes(history, StoreJson.Default.ListHistoryEntry));
            }
            catch (Exception e)
            {
                // As for the layout: escaping, it would end this writer with the list still pending, and no later save
                // would start one again.
                PersonalApps.ThisApp.Log($"history not saved: {e.Message}");
            }
            lock (HistoryLock)
            {
                if (ReferenceEquals(_pendingHistory, history))
                {
                    _pendingHistory = null;
                    return;
                }
            }
        }
    }

    /// <summary>Waits for a history save still being written (before quitting).</summary>
    public static void FlushHistory()
    {
        Task writer;
        lock (HistoryLock) writer = _historyWriter;
        writer.Wait(TimeSpan.FromSeconds(5));
    }

    private static T? TryRead<T>(string file, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : class
    {
        try
        {
            if (File.Exists(file)) return JsonSerializer.Deserialize(File.ReadAllText(file), type);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            PersonalApps.ThisApp.Log($"{Path.GetFileName(file)} not read: {e.Message}");
        }
        return null;
    }

    private static void Write(string file, byte[] bytes)
    {
        try
        {
            PersonalApps.SafeFile.Write(file, bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            PersonalApps.ThisApp.Log($"{Path.GetFileName(file)} not saved: {e.Message}");
        }
    }
}
