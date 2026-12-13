using Launchpad.Model;

namespace Launchpad.Search;

/// <summary>
/// The names an app is found by besides the one shown (5 Dec 2026, from what Windows' own search box finds):
/// <list type="bullet">
/// <item>its name in the other language, from Windows (计算器 for Calculator, 任务管理器 for Task Manager)
/// or, for well-known Chinese apps, from a list (WeChat for 微信), with a few plain words ("screenshot",
/// "browser"); the list is in OtherNames.Data.cs, made by tools/names. Counted as the name itself is, at
/// 0.9, the words as a Settings page's are (0.8, from a word's start);</item>
/// <item>Windows' own name for an app that was renamed;</item>
/// <item>technical names: a classic app's program when it is the app's own (see <see cref="OwnProgram"/>:
/// "cmd" for Command Prompt, "pwsh" for PowerShell 7, not "cmd" for the VS prompts that run cmd.exe with a
/// script), a Store app's command names ("mspaint",
/// "wt") and its package's name ("WindowsCalculator"). Typed whole, they count as the name's start;
/// from their start, as a loose match.</item>
/// </list>
/// </summary>
internal static partial class OtherNames
{
    private sealed record Names(string En, string Zh, string Words);

    /// <summary>An app's other names, worked out when the apps are read (see <see cref="Give"/>).</summary>
    internal sealed class Extra
    {
        public NameKey[] Names = Array.Empty<NameKey>();
        public NameKey? Words;
        /// <summary>Lower case, for typing whole.</summary>
        public string[] Technical = Array.Empty<string>();
        public NameKey[] TechnicalKeys = Array.Empty<NameKey>();
    }

    /// <summary>Gives each app its other names. Runs when the apps are read or an app is renamed; uses no dictionary and no disk.</summary>
    public static void Give(IEnumerable<Item> items)
    {
        List<Item> apps = items.Where(i => i.Kind == ItemKind.App).ToList();
        // A program run by one app only is that app's, whatever its shortcut passes it.
        Dictionary<string, int> runs = new(StringComparer.OrdinalIgnoreCase);
        foreach (Item item in apps)
            if (Program(item.App) is { } program) runs[program] = runs.GetValueOrDefault(program) + 1;
        foreach (Item item in apps) item.Extra = Of(item, runs);
    }

    private static Extra? Of(Item item, Dictionary<string, int> runs)
    {
        AppEntry? app = item.App;
        List<string> names = new();
        string? words = null;
        if (!string.Equals(item.Name, item.BaseName, StringComparison.OrdinalIgnoreCase) && item.BaseName.Length > 0) names.Add(item.BaseName);
        string? program = Program(app);
        Names? listed = List.GetValueOrDefault(item.Id);
        if (listed == null && program != null && (app?.Args == false || runs.GetValueOrDefault(program) == 1)) listed = List.GetValueOrDefault("file:" + program);
        if (listed != null)
        {
            foreach (string name in new[] { listed.En, listed.Zh })
                if (name.Length > 0 && !string.Equals(name, item.Name, StringComparison.OrdinalIgnoreCase) && !names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
            if (listed.Words.Length > 0) words = listed.Words;
        }
        List<string> technical = new();
        if (app != null)
        {
            if (app.IsStore)
            {
                // Microsoft.WindowsCalculator_8wekyb3d8bbwe!App: WindowsCalculator.
                string package = app.Parsing.Split('!')[0].Split('_')[0];
                string last = package[(package.LastIndexOf('.') + 1)..];
                if (last.Length >= 3 && !last.StartsWith('{')) technical.Add(last);
                if (app.Commands != null) technical.AddRange(app.Commands);
            }
            else if (program != null && OwnProgram(app, program, runs)) technical.Add(Path.GetFileNameWithoutExtension(program));
        }
        technical = technical.Where(t => t.Length > 0 && !string.Equals(t, item.Name, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0 && words == null && technical.Count == 0) return null;
        return new Extra
        {
            Names = names.Select(Listed).ToArray(),
            Words = words == null ? null : Listed(words),
            Technical = technical.Select(t => t.ToLowerInvariant()).ToArray(),
            TechnicalKeys = technical.Select(Technical).ToArray(),
        };
    }

    /// <summary>
    /// Each other name's key, made once and shared: the names are given again after every read of the Apps folder, rename
    /// and new folder, and are nearly always the same ones (0.3 ms and 280 KB on the window thread each time, made anew).
    /// Names are given on the window thread only.
    /// </summary>
    private static readonly Dictionary<string, NameKey> ListedKeys = new(), TechnicalKeys = new();

    private static NameKey Listed(string name) => ListedKeys.TryGetValue(name, out NameKey? key) ? key : ListedKeys[name] = NameKey.WithPinyin(name, Pinyin);

    private static NameKey Technical(string name) => TechnicalKeys.TryGetValue(name, out NameKey? key) ? key : TechnicalKeys[name] = NameKey.Of(name, false, pinyin: false);

    /// <summary>Programs that open what they are given: their names belong to no app that runs them with arguments.</summary>
    private static readonly HashSet<string> Openers = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "control.exe", "msiexec.exe", "wslg.exe", "rundll32.exe", "mmc.exe", "wscript.exe", "cscript.exe", "conhost.exe", "pythonw.exe", "pyw.exe",
    };

    /// <summary>
    /// Whether the program is the app's own, so its name finds the app: the shortcut passes it nothing; or no
    /// other app runs it, the arguments are only settings (pwsh.exe -WorkingDirectory ~, taskmgr.exe /7) and it
    /// isn't a program that opens other things. cmd finds Command Prompt, not the VS prompts (cmd.exe /k
    /// vcvars64.bat); explorer doesn't find the Windows SDK's shortcut (explorer.exe and a folder).
    /// </summary>
    private static bool OwnProgram(AppEntry app, string program, Dictionary<string, int> runs) =>
        app.Args == false || (app.Args == true && app.ArgsFile == false && runs.GetValueOrDefault(program) == 1 && !Openers.Contains(program));

    /// <summary>A classic app's program file name (cmd.exe, eventvwr.msc), lower case; null for a Store app or a shell item.</summary>
    private static string? Program(AppEntry? app)
    {
        if (app == null || app.IsStore) return null;
        string? file = app.Target ?? app.File;
        if (string.IsNullOrEmpty(file) || file.StartsWith('{')) return null;
        string name = Path.GetFileName(file).ToLowerInvariant();
        return name.EndsWith(".exe", StringComparison.Ordinal) || name.EndsWith(".msc", StringComparison.Ordinal) || name.EndsWith(".cpl", StringComparison.Ordinal) ? name : null;
    }

    /// <summary>
    /// How well an item matches what was typed, by its name and its other names: the best proper match
    /// (see <see cref="Match"/>), or else the best loose one.
    /// </summary>
    public static double Score(Typed typed, Item item)
    {
        double best = Match.Score(typed, item.Key);
        Extra? extra = item.Extra;
        if (extra != null)
        {
            // A little below the name shown, so "mi" still finds Microsoft Edge before Command Prompt, whose
            // Chinese name 命令提示符 starts with "ming".
            foreach (NameKey name in extra.Names) best = Math.Max(best, 0.9 * Match.Score(typed, name));
            if (extra.Words != null)
            {
                double word = Match.Score(typed, extra.Words);
                if (word >= 65) best = Math.Max(best, 0.8 * word);
            }
            if (extra.Technical.Contains(typed.Text)) best = Math.Max(best, 80);
        }
        if (best >= Match.Proper) return best;
        double loose = Match.Loose(typed, item.Key);
        if (extra != null)
        {
            foreach (NameKey name in extra.Names) loose = Math.Max(loose, Match.Loose(typed, name));
            if (extra.Words != null) loose = Math.Max(loose, Match.Loose(typed, extra.Words, inOrder: false));
            if (typed.Text.Length >= 3)
                foreach (NameKey name in extra.TechnicalKeys)
                    if (Match.Score(typed, name) >= 65) loose = Math.Max(loose, 20);
        }
        return Math.Max(best, loose);
    }
}
