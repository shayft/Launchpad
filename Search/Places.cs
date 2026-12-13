using Launchpad.Model;

namespace Launchpad.Search;

/// <summary>
/// Where the files are that Gu would never open from a search (Gu, 6 Dec 2026: "files that I may never use"):
/// over 47 searches, about three quarters of This PC's first rows were in such places. Ranker leaves them out
/// of the first rows unless they were opened or are in Gu's own folders (see <see cref="Ranker"/>):
/// <list type="bullet">
/// <item>programs' own folders, anywhere: where Windows' uninstall records say apps are installed, the
/// folder of each app's program (Gu installs most on D:, as D:\Git and D:\Steam), and a drive's folder, or
/// one inside it, that looks like a program's (see <see cref="LooksLikeProgram"/>: D:\MinGW64, D:\Windhawk,
/// which Windows has no record of), besides Program Files, ProgramData and AppData;</item>
/// <item>tools' settings folders in the user folder (.claude, .codex, .cache, .vscode);</item>
/// <item>Store apps' folders and Windows' app data on any drive (WindowsApps, WpSystem);</item>
/// <item>machine files (.dll, .mui, .pri) and names a machine made (a long run of hex digits, a GUID);</item>
/// <item>other accounts' user folders;</item>
/// <item>caches, logs and temp folders, and build and package folders (bin, obj, site-packages), anywhere.</item>
/// </list>
/// </summary>
internal static partial class Places
{
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
    private static readonly string Users = Path.GetDirectoryName(Profile) ?? "";
    private static readonly string Public = Path.Combine(Users, "Public");
    /// <summary>Where tools' settings folders in the user folder start (.cache, .vscode).</summary>
    private static readonly string ProfileDot = Profile + "\\.";

    /// <summary>Gu's own folders: never a program's folder, and what is in them is always kept (see Ranker).</summary>
    public static readonly string[] Own = new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Ranker.DownloadsFolder,
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        Environment.GetEnvironmentVariable("OneDrive") ?? "",
    }.Where(f => f.Length > 3).Select(f => f.TrimEnd('\\')).ToArray();

    private static readonly string[] Always = new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Path.Combine(Profile, "AppData"),
    }.Where(f => f.Length > 3).Select(f => f.TrimEnd('\\')).ToArray();

    /// <summary>Folders named so are no one's documents, wherever they are.</summary>
    private static readonly NameSet Segments = new(
        "WindowsApps", "WpSystem", "cache", "caches", "code cache", "gpucache", "shadercache", "webcache", "cache_data", "temp", "tmp", ".tmp",
        "log", "logs", "crashpad", "crashdumps", "dumps", "bin", "obj", "site-packages", ".venv", "venv", "packages", ".nuget", "__pycache__", ".git");

    private static readonly NameSet MachineKinds = new(
        ".dll", ".sys", ".tmp", ".log", ".cache", ".pyc", ".pyd", ".obj", ".pdb", ".mui", ".pri", ".pak", ".dat", ".bin", ".h", ".lib", ".winmd",
        ".map", ".etl", ".idx", ".manifest", ".cat", ".admx", ".adml", ".mo", ".qm", ".dlg", ".lock", ".ldb");

    private static readonly object Gate = new();
    private static string[] _appFolders = Array.Empty<string>();
    private static string[]? _installed;

    /// <summary>The apps were read again: their folders now, Windows' uninstall records at the next search.</summary>
    public static void SetApps(IEnumerable<AppEntry> apps)
    {
        List<string> folders = new();
        foreach (AppEntry app in apps)
        {
            if (app.IsStore) continue;
            string? file = app.Target ?? app.File;
            if (string.IsNullOrEmpty(file) || file.StartsWith('{') || !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            // The program's own folder only: D:\Projects\Handoff\app for an app built in a project, not the project around it.
            string? folder = Path.GetDirectoryName(file);
            if (folder != null && MayBeProgram(folder)) folders.Add(folder.TrimEnd('\\'));
        }
        lock (Gate)
        {
            _appFolders = folders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            _installed = null;
        }
        Looked.Clear();
    }

    /// <summary>
    /// A folder that may be a program's: not a drive's top, not the user folder or the folder of all users, and
    /// neither one of Gu's own folders nor a folder holding one (a program kept on the Desktop doesn't make the
    /// Desktop a program's folder).
    /// </summary>
    private static bool MayBeProgram(string folder)
    {
        string f = folder.TrimEnd('\\');
        if (f.Length <= 3 || string.Equals(f, Profile, StringComparison.OrdinalIgnoreCase) || string.Equals(f, Users, StringComparison.OrdinalIgnoreCase)) return false;
        return !Own.Any(o => string.Equals(o, f, StringComparison.OrdinalIgnoreCase) || Under(o, f));
    }

    /// <summary>Where Windows' uninstall records say apps are installed (InstallLocation), read once after the apps change.</summary>
    private static string[] Installed()
    {
        lock (Gate)
        {
            if (_installed != null) return _installed;
        }
        List<string> found = new();
        foreach ((Microsoft.Win32.RegistryKey root, string path) in new[]
        {
            (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Microsoft.Win32.Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        })
        {
            try
            {
                using Microsoft.Win32.RegistryKey? key = root.OpenSubKey(path);
                if (key == null) continue;
                foreach (string name in key.GetSubKeyNames())
                {
                    using Microsoft.Win32.RegistryKey? app = key.OpenSubKey(name);
                    if (app?.GetValue("InstallLocation") is string location && location.Trim().Trim('"').TrimEnd('\\') is { Length: > 3 } folder && MayBeProgram(folder))
                        found.Add(folder);
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
        string[] installed = found.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        lock (Gate) _installed = installed;
        return installed;
    }

    /// <summary>
    /// Whether a file or folder is in a place, or of a kind, Gu would never open from a search (see the class). Run for
    /// every file Everything finds, so it reads the path in place, making no strings of its parts.
    /// </summary>
    public static bool Clutter(string fullPath, bool isFolder)
    {
        ReadOnlySpan<char> path = fullPath.AsSpan().TrimEnd('\\');
        string[] apps;
        lock (Gate) apps = _appFolders;
        if (UnderAny(path, Always) || AtOrUnderAny(path, apps) || AtOrUnderAny(path, Installed())) return true;
        Span<Range> parts = Parts(path, stackalloc Range[128]);
        // D:\MinGW64\..., D:\Windows Kits\10\...: a drive's folder, or one in it, that looks like a program's.
        if (parts.Length >= 2 && path[parts[0]] is [_, ':'] && !Under(path, Users))
        {
            string first = string.Concat(path[parts[0]], "\\", path[parts[1]]);
            if (LooksLikeProgram(first)) return true;
            if (parts.Length >= 3 && LooksLikeProgram(string.Concat(first, "\\", path[parts[2]]))) return true;
        }
        // %USERPROFILE%\.cache, \.vscode: tools keep their settings in folders whose names start with a dot.
        if (path.Length > Profile.Length + 2 && path.StartsWith(ProfileDot, StringComparison.OrdinalIgnoreCase)) return true;
        // Another account's folder, not the shared Public one.
        if (Users.Length > 3 && Under(path, Users) && !Under(path, Profile) && !path.Equals(Profile, StringComparison.OrdinalIgnoreCase) && !Under(path, Public)) return true;
        for (int i = 1; i < parts.Length - 1; i++)
            if (Segments.Contains(path[parts[i]])) return true;
        ReadOnlySpan<char> name = parts.Length > 0 ? path[parts[^1]] : path;
        if (!isFolder && MachineKinds.Contains(Path.GetExtension(name))) return true;
        return MachineMade(isFolder ? name : Path.GetFileNameWithoutExtension(name));
    }

    /// <summary>Kinds of file only programs read: no one opens one by hand (8 Dec 2026).</summary>
    private static readonly NameSet NeverKinds = new(
        ".dll", ".sys", ".mui", ".mun", ".pri", ".lib", ".a", ".pdb", ".pyc", ".pyd", ".pyo", ".winmd", ".cat", ".etl", ".pf", ".ldb",
        ".tlog", ".ilk", ".exp", ".ipch", ".pch", ".tmp", ".node", ".manifest", ".admx", ".adml", ".mo", ".qm");

    /// <summary>Folders, anywhere, whose insides only programs read: browsers' and apps' storage, code's packages, Windows' own.</summary>
    private static readonly NameSet NeverSegments = new(
        "$Recycle.Bin", "System Volume Information", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS", "WinSxS", "DriverStore",
        "IndexedDB", "Local Storage", "Session Storage", "Service Worker", "CacheStorage", "Cache", "Code Cache", "Cache_Data", "GPUCache",
        "GrShaderCache", "ShaderCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "blob_storage", "INetCache", "WebCache",
        "Crashpad", "CrashDumps", ".tmp", "node_modules", "site-packages", "dist-packages", "__pycache__", ".git", ".svn", ".hg");

    /// <summary>Windows' own folders no one opens anything in (System32 itself isn't one: cmd, notepad and the hosts file are there).</summary>
    private static readonly string[] WindowsInsides = new[]
    {
        "WinSxS", "Installer", "assembly", "servicing", "SoftwareDistribution", "Prefetch", "SysWOW64", "SystemApps", "INF", "Temp",
        "Microsoft.NET", "LiveKernelReports", @"System32\DriverStore", @"System32\catroot", @"System32\catroot2", @"System32\config",
    }.Select(f => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows) is { Length: > 0 } w ? w : @"C:\Windows", f)).ToArray();

    /// <summary>
    /// Whether a file or folder is one Gu will never open (Gu, 8 Dec 2026: "100% sure"), so the search bar never
    /// lists it, even if it was opened once or nothing else is found; This PC in the Launchpad still does. Only
    /// what is certain: the machine's own kinds of file (.dll, .mui, .pdb…), anything inside browsers' and apps'
    /// storage (IndexedDB, Cache…), code's packages (node_modules, site-packages, .git) and Windows' insides
    /// (WinSxS, Installer, SysWOW64…), and names a machine made (a GUID, a long run of hex digits) outside Gu's
    /// own folders. Not Program Files, AppData or logs, which <see cref="Clutter"/> keeps back without hiding.
    /// </summary>
    public static bool Never(string fullPath, bool isFolder)
    {
        ReadOnlySpan<char> path = fullPath.AsSpan().TrimEnd('\\');
        ReadOnlySpan<char> name = Path.GetFileName(path);
        if (!isFolder && NeverKinds.Contains(Path.GetExtension(name))) return true;
        Span<Range> parts = Parts(path, stackalloc Range[128]);
        // The folders it is in, not its own name: a folder called Cache can still be found.
        for (int i = 1; i < parts.Length - 1; i++)
            if (NeverSegments.Contains(path[parts[i]])) return true;
        return UnderAny(path, WindowsInsides) || (!UnderAny(path, Own) && MachineMade(isFolder ? name : Path.GetFileNameWithoutExtension(name)));
    }

    /// <summary>What <see cref="LooksLikeProgram"/> found for each folder, until the apps are read again.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Looked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A folder that holds a program, by what is in it: libraries (.dll), an uninstaller (unins000.exe,
    /// uninstall.exe), a program named like the folder (D:\Windhawk\windhawk.exe), or bin with lib or include
    /// beside it (D:\MinGW64). None of Gu's own folders on drive D: looked so (every top folder and the ones
    /// inside it checked, 6 Dec 2026). Never Gu's own folders or one holding them.
    /// Looked at once and remembered.
    /// </summary>
    internal static bool LooksLikeProgram(string folder) => Looked.GetOrAdd(folder, f =>
    {
        if (!MayBeProgram(f)) return false;
        try
        {
            string name = Path.GetFileName(f);
            foreach (string file in Directory.EnumerateFiles(f))
            {
                string leaf = Path.GetFileName(file);
                if (leaf.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return true;
                if (!leaf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                string stem = leaf[..^4];
                if (Launchpad.Model.Apps.IsUninstallerFile(file) || stem.StartsWith("unins", StringComparison.OrdinalIgnoreCase)) return true;
                if (stem.Length >= 3 && name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return Directory.Exists(Path.Combine(f, "bin")) && (Directory.Exists(Path.Combine(f, "lib")) || Directory.Exists(Path.Combine(f, "include")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    });

    /// <summary>A name a machine made: 16 or more hex digits in a row with a digit among them (WeChat's 080c7066…), or a GUID.</summary>
    internal static bool MachineMade(ReadOnlySpan<char> name)
    {
        int run = 0, best = 0;
        bool digit = false, bestDigit = false;
        foreach (char c in name)
        {
            if (char.IsAsciiHexDigit(c))
            {
                run++;
                digit |= char.IsAsciiDigit(c);
                if (run > best)
                {
                    best = run;
                    bestDigit = digit;
                }
            }
            else
            {
                run = 0;
                digit = false;
            }
        }
        return (best >= 16 && bestDigit) || (name.Length >= 36 && GuidPattern().IsMatch(name));
    }

    [System.Text.RegularExpressions.GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial System.Text.RegularExpressions.Regex GuidPattern();

    /// <summary>The path's parts between backslashes, empty ones left out: in <paramref name="room"/> when they fit, as they nearly always do.</summary>
    private static Span<Range> Parts(ReadOnlySpan<char> path, Span<Range> room)
    {
        if (path.Length >= 2 * room.Length) room = new Range[path.Length / 2 + 1];
        return room[..path.Split(room, '\\', StringSplitOptions.RemoveEmptyEntries)];
    }

    /// <summary>Whether the path is inside the folder, written with a backslash at its end or without.</summary>
    internal static bool Under(ReadOnlySpan<char> path, string folder)
    {
        ReadOnlySpan<char> f = folder.AsSpan().TrimEnd('\\');
        return folder.Length > 0 && path.Length > f.Length && path[f.Length] == '\\' && path.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool UnderAny(ReadOnlySpan<char> path, string[] folders)
    {
        foreach (string folder in folders)
            if (Under(path, folder)) return true;
        return false;
    }

    private static bool AtOrUnderAny(ReadOnlySpan<char> path, string[] folders)
    {
        foreach (string folder in folders)
            if (Under(path, folder) || path.Equals(folder, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

/// <summary>Names looked up whatever their case, also by a piece of a longer text (a path's part), which then needn't become a string.</summary>
internal sealed class NameSet(params string[] names)
{
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _names = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

    public bool Contains(ReadOnlySpan<char> name) => _names.Contains(name);
}
