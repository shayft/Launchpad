using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using static Launchpad.Model.Native;

namespace Launchpad.Model;

/// <summary>
/// One thread kept for the shell's COM objects, which want a single-threaded apartment. The Apps
/// folder, icons and launching all run here, so the window's thread never waits on the shell.
/// It sleeps while there is nothing to do.
/// </summary>
internal static class ShellThread
{
    private static readonly BlockingCollection<Action> Jobs = Start("shell");
    /// <summary>
    /// The icons in search results are read on a thread of their own: a file on a slow or missing
    /// drive can take seconds, and opening a result must not wait behind it.
    /// </summary>
    private static readonly BlockingCollection<Action> IconJobs = Start("icons");

    private static BlockingCollection<Action> Start(string name)
    {
        BlockingCollection<Action> jobs = new();
        Thread thread = new(() =>
        {
            foreach (Action job in jobs.GetConsumingEnumerable())
            {
                try
                {
                    job();
                }
                catch (Exception e)
                {
                    PersonalApps.ThisApp.Log($"{name}: {e}");
                }
            }
        }) { IsBackground = true, Name = name };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return jobs;
    }

    public static void PostIcon(Action job) => IconJobs.Add(job);

    public static void Post(Action job) => Jobs.Add(job);

    public static Task<T> Run<T>(Func<T> job)
    {
        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Jobs.Add(() =>
        {
            try
            {
                done.SetResult(job());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        return done.Task;
    }
}

/// <summary>An app from Windows' Apps folder, the same list as Start's All apps.</summary>
internal sealed record AppEntry(string Parsing, string Name, string? Target)
{
    /// <summary>Store apps are named PackageFamily!App.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsStore => Parsing.Contains('!') && !Parsing.Contains('\\');

    [System.Text.Json.Serialization.JsonIgnore]
    public string Id => "app:" + Parsing;

    /// <summary>A classic app's own file, found while the Apps folder is read (on the shell thread, not the window's).</summary>
    public string? File { get; init; }

    /// <summary>
    /// Whether its shortcut passes its program arguments (cmd.exe /k for a VS prompt), so the program's name
    /// isn't one it is found by (see <see cref="Search.OtherNames"/>); null in an apps.json from before 5 Dec
    /// 2026, until the Apps folder is read again.
    /// </summary>
    public bool? Args { get; init; }

    /// <summary>
    /// Whether those arguments name another file it then opens (a script, a folder: <c>cmd.exe /k vcvars64.bat</c>),
    /// rather than only settings (<c>pwsh.exe -WorkingDirectory ~</c>, <c>taskmgr.exe /7</c>); null until read.
    /// </summary>
    public bool? ArgsFile { get; init; }

    /// <summary>A Store app's command names ("mspaint", "wt"), from its folder in %LocalAppData%\Microsoft\WindowsApps.</summary>
    public string[]? Commands { get; init; }

    /// <summary>
    /// For a Store app, whether Windows offers to run it as administrator (its own menu has "runas", as for
    /// Terminal, Notepad, Paint; not for Calculator or Settings, which Windows can't run so): read once per app
    /// (8 Dec 2026). Null for a classic app, which always can, and in an apps.json from before.
    /// </summary>
    public bool? Admin { get; init; }
}

internal static class Apps
{
    /// <summary>Words of names left out, matched as whole words, plural too ("help" and "Manuals", not "Helper"; 4 Dec 2026).</summary>
    private static readonly string[] SkipWords = { "readme", "read me", "help", "帮助", "documentation", "manual", "website", "web site", "license", "release notes", "changelog" };
    private static readonly string[] UninstallWords = { "uninstall", "卸载" };
    private static readonly string[] SkipEndings = { ".url", ".txt", ".chm", ".htm", ".html", ".pdf", ".rtf", ".md", ".ini", ".log", ".hlp", ".xml" };

    /// <summary>
    /// Store apps Windows offers to run as administrator, by app, as found: an app's menu takes about 8 ms to read
    /// (36 Store apps here, 8 Dec 2026), so each is read once, not at every read of the Apps folder.
    /// </summary>
    private static readonly ConcurrentDictionary<string, bool> AdminFound = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every app in shell:AppsFolder, leaving out uninstallers, help and readme files and website links. Runs on the shell thread.</summary>
    /// <param name="known">The apps as read before, whose Store apps' <see cref="AppEntry.Admin"/> needn't be read again.</param>
    public static List<AppEntry> Scan(IEnumerable<AppEntry>? known = null)
    {
        foreach (AppEntry app in known ?? Array.Empty<AppEntry>())
            if (app.Admin is { } admin) AdminFound.TryAdd(app.Parsing, admin);
        List<AppEntry> found = new();
        Guid iid = IidShellItem;
        if (SHCreateItemFromParsingName("shell:AppsFolder", 0, ref iid, out nint folderPointer) != 0) return found;
        IShellItem folder = (IShellItem)Com.Wrap(folderPointer);
        Guid bhid = BhidEnumItems, enumIid = IidEnumShellItems;
        if (folder.BindToHandler(0, ref bhid, ref enumIid, out nint enumPointer) != 0)
        {
            Com.Release(folder);
            return found;
        }
        IEnumShellItems items = (IEnumShellItems)Com.Wrap(enumPointer);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string[]> commands = StoreCommands();
        string self = Environment.ProcessPath ?? "";
        while (items.Next(1, out nint itemPointer, out uint fetched) == 0 && fetched == 1)
        {
            if (itemPointer == 0) break;
            IShellItem item = (IShellItem)Com.Wrap(itemPointer);
            try
            {
                string? name = Display(item, SigdnNormalDisplay);
                string? parsing = Display(item, SigdnParentRelativeParsing);
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(parsing)) continue;
                string? target = null;
                bool args = false, argsFile = false;
                if (item is IShellItem2 item2)
                {
                    PropertyKey key = LinkTargetParsingPath;
                    if (item2.GetString(ref key, out nint p) == 0) target = TakeString(p);
                    PropertyKey passed = LinkArguments;
                    if (item2.GetString(ref passed, out nint a) == 0 && TakeString(a) is { } text && text.Trim().Length > 0)
                    {
                        args = true;
                        argsFile = NamesFile(text);
                    }
                }
                if (!Wanted(name, parsing, target)) continue;
                if (target != null && string.Equals(target, self, StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(parsing))
                {
                    AppEntry entry = new(parsing, name, target) { Args = args, ArgsFile = argsFile };
                    found.Add(entry.IsStore
                        ? entry with { Commands = commands.GetValueOrDefault(parsing.Split('!')[0]), Admin = AdminFound.GetOrAdd(parsing, _ => Verbs(item).Contains("runas")) }
                        : entry with { File = FileOf(entry) });
                }
            }
            finally
            {
                Com.Release(item);
            }
        }
        Com.Release(items);
        Com.Release(folder);
        return LeaveOutUninstallers(found);
    }

    /// <summary>
    /// Whether a shortcut's arguments name a file or folder: a drive or network path, an environment
    /// variable, or a name with a script's or document's extension.
    /// </summary>
    internal static bool NamesFile(string arguments) =>
        System.Text.RegularExpressions.Regex.IsMatch(arguments, @"[A-Za-z]:\\|\\\\|%\w+%|\.(bat|cmd|ps1|psm1|dll|py|pyw|js|vbs|msc|cpl|exe|lnk|ahk|jar|txt|html?|xml|json)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Store apps' command names by package family: Windows keeps one small file for each, named as typed
    /// (mspaint.exe for Paint, wt.exe for Terminal), in %LocalAppData%\Microsoft\WindowsApps\&lt;family&gt;.
    /// </summary>
    /// <param name="folder">That folder, or another for a test.</param>
    internal static Dictionary<string, string[]> StoreCommands(string? folder = null)
    {
        Dictionary<string, string[]> found = new(StringComparer.OrdinalIgnoreCase);
        string[] families;
        try
        {
            families = Directory.GetDirectories(folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return found;
        }
        // One folder that can't be read loses only its own app's names.
        foreach (string family in families)
        {
            try
            {
                string[] names = Directory.EnumerateFiles(family, "*.exe").Select(Path.GetFileNameWithoutExtension).OfType<string>().ToArray();
                if (names.Length > 0) found[Path.GetFileName(family)] = names;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return found;
    }

    /// <summary>
    /// Uninstallers named like one ("Uninstall Node.js", "卸载 腾讯会议") whose program isn't one already
    /// known to be an uninstaller (see <see cref="IsUninstallerFile"/>): left out when the rest of the name
    /// is empty or names another app in the list. Every name with "uninstall" in it was left out until
    /// 4 Dec 2026, Uninstall Tool, a program of its own, included.
    /// </summary>
    internal static List<AppEntry> LeaveOutUninstallers(List<AppEntry> apps)
    {
        static string Rest(string name, string word) => name.Remove(name.IndexOf(word, StringComparison.OrdinalIgnoreCase), word.Length).Trim(' ', '-', '_', ':', '.', '(', ')').ToLowerInvariant();
        static bool Starts(string longer, string shorter) => longer.Length > shorter.Length && longer.StartsWith(shorter, StringComparison.Ordinal) && !char.IsLetterOrDigit(longer[shorter.Length]);
        HashSet<string> names = new(apps.Select(a => a.Name.Trim().ToLowerInvariant()));
        return apps.Where(app =>
        {
            string? word = UninstallWords.FirstOrDefault(w => app.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
            if (word == null) return true;
            string rest = Rest(app.Name, word);
            if (rest.Length == 0) return false;
            return !names.Any(other => other.Length >= 2 && (other == rest || Starts(rest, other) || Starts(other, rest)));
        }).ToList();
    }

    /// <summary>A program file that is an uninstaller by its name: unins000.exe, uninst.exe, uninstall.exe, WeMeetUninstall.exe.</summary>
    internal static bool IsUninstallerFile(string path)
    {
        string file = Path.GetFileName(path).ToLowerInvariant();
        if (!file.EndsWith(".exe", StringComparison.Ordinal)) return false;
        string stem = file[..^4];
        return System.Text.RegularExpressions.Regex.IsMatch(stem, @"^unins\d*$") || stem.EndsWith("uninst", StringComparison.Ordinal)
            || stem.EndsWith("uninstall", StringComparison.Ordinal) || stem.EndsWith("uninstaller", StringComparison.Ordinal);
    }

    private static bool HasWord(string lower, string word) =>
        word.Any(NameKeyIsChinese) ? lower.Contains(word, StringComparison.Ordinal)
            : System.Text.RegularExpressions.Regex.IsMatch(lower, $@"(?<![\p{{L}}\p{{N}}]){System.Text.RegularExpressions.Regex.Escape(word)}s?(?![\p{{L}}\p{{N}}])");

    private static bool NameKeyIsChinese(char c) => Launchpad.Search.NameKey.IsChinese(c);

    internal static bool Wanted(string name, string parsing, string? target)
    {
        string lower = name.ToLowerInvariant();
        bool store = parsing.Contains('!') && !parsing.Contains('\\');
        if (parsing.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;
        string ending = (target ?? parsing).ToLowerInvariant();
        if (SkipEndings.Any(ending.EndsWith)) return false;
        if (IsUninstallerFile(target ?? parsing)) return false;
        // Store apps are real apps whatever they are called ("Get Help" is one).
        if (!store && SkipWords.Any(w => HasWord(lower, w))) return false;
        if (lower == "launchpad") return false;
        return true;
    }

    /// <summary>
    /// The commands an item's own menu offers, by their names in code ("open", "runas"), as Explorer's right-click
    /// shows them. Runs on the shell thread.
    /// </summary>
    internal static List<string> Verbs(IShellItem item)
    {
        List<string> verbs = new();
        Guid bhid = BhidSFUIObject, iid = IidContextMenu;
        if (item.BindToHandler(0, ref bhid, ref iid, out nint pointer) != 0 || pointer == 0) return verbs;
        IContextMenu menu = (IContextMenu)Com.Wrap(pointer);
        nint popup = CreatePopupMenu(), name = Marshal.AllocHGlobal(520);
        try
        {
            const uint First = 1;
            if (popup == 0 || menu.QueryContextMenu(popup, 0, First, 0x7FFF, 0) < 0) return verbs;
            int count = GetMenuItemCount(popup);
            for (int i = 0; i < count; i++)
            {
                // Separators and submenus have no command of their own.
                uint id = GetMenuItemID(popup, i);
                if (id == uint.MaxValue || id < First) continue;
                Marshal.WriteInt16(name, 0);
                if (menu.GetCommandString(id - First, 4 /* GCS_VERBW */, 0, name, 260) == 0 && Marshal.PtrToStringUni(name) is { Length: > 0 } verb)
                    verbs.Add(verb);
            }
            return verbs;
        }
        finally
        {
            if (popup != 0) DestroyMenu(popup);
            Marshal.FreeHGlobal(name);
            Com.Release(menu);
        }
    }

    public static string? Display(IShellItem item, uint kind) =>
        item.GetDisplayName(kind, out nint p) == 0 ? TakeString(p) : null;

    /// <summary>Opens an app, file, folder or link the way Explorer would. <paramref name="admin"/> runs it as administrator.</summary>
    public static void Launch(string id, string? fallbackPath, bool admin)
    {
        ShellThread.Post(() =>
        {
            ShellExecuteInfo info = new() { cbSize = Marshal.SizeOf<ShellExecuteInfo>(), nShow = 1, lpVerb = admin ? "runas" : null };
            nint pidl = 0;
            if (id.StartsWith("app:"))
            {
                // Classic and Store apps both start through their own shell item, one path for both kinds.
                if (SHParseDisplayName("shell:AppsFolder\\" + id[4..], 0, out pidl, 0, out _) == 0)
                {
                    info.fMask = 0x0000000C; // SEE_MASK_INVOKEIDLIST
                    info.lpIDList = pidl;
                }
                else info.lpFile = fallbackPath;
            }
            else if (id.StartsWith("path:")) info.lpFile = id[5..];
            else if (id.StartsWith("url:")) info.lpFile = id[4..];
            if (info.lpFile == null && info.lpIDList == 0) return;
            if (!ShellExecuteEx(ref info)) PersonalApps.ThisApp.Log($"launch failed: {id} {Marshal.GetLastWin32Error()}");
            if (pidl != 0) CoTaskMemFree(pidl);
        });
    }

    /// <summary>Opens Explorer with the file or folder selected.</summary>
    public static void ShowInFolder(string path)
    {
        try
        {
            if (Directory.Exists(path) || File.Exists(path))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception e)
        {
            PersonalApps.ThisApp.Log($"open location: {e.Message}");
        }
    }

    /// <summary>A search of the web for the text: Google's, as Chrome searches here when nothing else is set (Gu, 5 Dec 2026).</summary>
    public static string SearchUrl(string text) => "https://www.google.com/search?q=" + Uri.EscapeDataString(text);

    /// <summary>
    /// Chrome's program, as Windows' App Paths name it (this user's install first, then the machine's), or
    /// null where Chrome isn't installed. LAUNCHPAD_CHROME, a test's stand-in, comes before both.
    /// </summary>
    public static string? ChromePath()
    {
        if (Environment.GetEnvironmentVariable("LAUNCHPAD_CHROME") is { Length: > 0 } test && File.Exists(test)) return test;
        foreach (Microsoft.Win32.RegistryKey root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            using Microsoft.Win32.RegistryKey? key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe");
            if (key?.GetValue(null) is string value && value.Trim('"') is { Length: > 0 } path && File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>
    /// Searches the web for the text in Chrome (Gu, 5 Dec 2026): a running Chrome opens it in a new tab of
    /// its last window, and one that isn't running starts with it. Where Chrome isn't installed, the
    /// default browser opens it. What was searched is never logged.
    /// </summary>
    public static void SearchWeb(string text, string? chrome) => OpenWeb(SearchUrl(text), chrome);

    /// <summary>
    /// Opens a web address in Chrome as the web search does (a new tab, or Chrome starts with it), or in the
    /// default browser where Chrome isn't installed (8 Dec 2026). Never logged.
    /// </summary>
    public static void OpenWeb(string url, string? chrome)
    {
        // A quote in a typed address would end Chrome's argument early.
        url = url.Replace("\"", "%22");
        ShellThread.Post(() =>
        {
            ShellExecuteInfo info = new() { cbSize = Marshal.SizeOf<ShellExecuteInfo>(), nShow = 1, lpFile = chrome ?? url, lpParameters = chrome != null ? "\"" + url + "\"" : null };
            if (!ShellExecuteEx(ref info)) PersonalApps.ThisApp.Log($"opening the web failed: {Marshal.GetLastWin32Error()}");
        });
    }

    /// <summary>A classic app's own file, from its shortcut or from a known-folder path such as {6D809377-...}\App\App.exe.</summary>
    public static string? FileOf(AppEntry app)
    {
        if (app.Target != null && File.Exists(app.Target)) return app.Target;
        string p = app.Parsing;
        if (p.Length > 38 && p[0] == '{' && p[37] == '}')
        {
            if (Guid.TryParse(p[1..37], out Guid folder) && SHGetKnownFolderPath(folder, 0, 0, out nint path) == 0)
            {
                string? root = TakeString(path);
                if (root != null)
                {
                    string full = Path.Combine(root, p[39..]);
                    if (File.Exists(full)) return full;
                }
            }
        }
        if (File.Exists(p)) return p;
        return null;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([In, MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, nint token, out nint path);
}
