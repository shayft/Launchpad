using Launchpad.Model;

namespace Launchpad.Search;

/// <summary>A This PC result with its score, part by part, for the Alt breakdown.</summary>
/// <param name="Rare">In a folder rarely opened (Program Files, AppData, a build folder) or of a junk kind (.dll, .log).</param>
/// <param name="Clutter">
/// In a place or of a kind Gu would never open from a search (see <see cref="Places"/>), and neither opened nor in
/// Gu's own folders: left out of the first rows, listed after the rest under Show more (Gu, 6 Dec 2026).
/// </param>
/// <param name="Never">One no one opens by hand (see <see cref="Places.Never"/>): never in the search bar, opened or not; the Launchpad still lists it.</param>
public sealed record Ranked(Hit Hit, double Match, double You, double Recent, double Place, double Kind, bool Rare = false, bool Clutter = false, bool Never = false)
{
    public double Bracket => Math.Max(0.1, 1 + You + Recent + Place + Kind);
    public double Score => Match * Bracket;

    /// <summary>
    /// Rare, or matched only inside a word or by its folder ("exel" in texels.js), and never opened: not
    /// through Launchpad, not with a run count in Everything, not in Windows' Recent files. The search bar
    /// shows it after the Launchpad's guesses (6 Dec 2026: Claude's two "pwsh" folders in AppData came before
    /// PowerShell 7).
    /// </summary>
    public bool Weak => (Rare || Match < 50) && You <= 0 && Recent < 0.6;
}

/// <summary>
/// What Launchpad remembers about use: what was opened through it, with what text typed, and
/// Windows' Recent files list. It lives only on this PC.
/// </summary>
internal static class Usage
{
    private const int MaxHistory = 5000;
    private static List<HistoryEntry> _history = new();
    /// <summary>The same entries by what was opened, so scoring hundreds of results doesn't read the whole history for each.</summary>
    private static Dictionary<string, List<HistoryEntry>> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Recent = new(StringComparer.OrdinalIgnoreCase);
    private static FileSystemWatcher? _watcher;
    private static readonly object Gate = new();

    public static void Load()
    {
        _history = Store.LoadHistory();
        Reindex();
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        Task.Run(() =>
        {
            try
            {
                foreach (string link in Directory.EnumerateFiles(folder, "*.lnk"))
                    lock (Gate) Recent.Add(Path.GetFileNameWithoutExtension(link));
                _watcher = new FileSystemWatcher(folder, "*.lnk") { NotifyFilter = NotifyFilters.FileName };
                _watcher.Created += (_, e) => { lock (Gate) Recent.Add(Path.GetFileNameWithoutExtension(e.Name ?? "")); };
                _watcher.Renamed += (_, e) => { lock (Gate) Recent.Add(Path.GetFileNameWithoutExtension(e.Name ?? "")); };
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception e)
            {
                PersonalApps.ThisApp.Log($"recent files: {e.Message}");
            }
        });
    }

    public static void Opened(string key, string typed)
    {
        _history.Add(new HistoryEntry { K = key, T = DateTimeOffset.Now.ToUnixTimeMilliseconds(), Q = typed.Trim().ToLowerInvariant() });
        if (_history.Count > MaxHistory) _history.RemoveRange(0, _history.Count - MaxHistory);
        // Made anew rather than changed in place: a This PC search may still be reading the old one on another thread.
        // (Small: 154 entries on Gu's PC on 7 Dec 2026, at most 5,000.)
        Reindex();
        Store.SaveHistory(new List<HistoryEntry>(_history));
    }

    public static void Clear()
    {
        _history.Clear();
        Reindex();
        Store.SaveHistory(new List<HistoryEntry>());
    }

    private static void Reindex()
    {
        Dictionary<string, List<HistoryEntry>> byKey = new(StringComparer.OrdinalIgnoreCase);
        foreach (HistoryEntry entry in _history)
        {
            if (!byKey.TryGetValue(entry.K, out List<HistoryEntry>? list)) byKey[entry.K] = list = new();
            list.Add(entry);
        }
        _byKey = byKey;
    }

    /// <summary>
    /// Each open through Launchpad +0.3, halving every 14 days (at most 1.2), and +0.8 when what has
    /// been typed so far begins an earlier search after which this was opened.
    /// </summary>
    public static double You(string key, string typed)
    {
        double opens = 0;
        bool searched = false;
        string q = typed.Trim().ToLowerInvariant();
        long now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        if (!_byKey.TryGetValue(key, out List<HistoryEntry>? entries)) return 0;
        foreach (HistoryEntry entry in entries)
        {
            double days = (now - entry.T) / 86_400_000.0;
            opens += 0.3 * Math.Pow(0.5, days / 14);
            if (q.Length > 0 && entry.Q.StartsWith(q, StringComparison.Ordinal)) searched = true;
        }
        return Math.Min(1.2, opens) + (searched ? 0.8 : 0);
    }

    /// <summary>
    /// Whether this was opened after typing something that begins with what is typed now ("pws" after
    /// "pwsh"): a guess picked so is a proper match from then on (6 Dec 2026).
    /// </summary>
    public static bool Searched(string key, string typed)
    {
        string q = typed.Trim().ToLowerInvariant();
        return q.Length > 0 && _byKey.TryGetValue(key, out List<HistoryEntry>? entries) && entries.Any(e => e.Q.StartsWith(q, StringComparison.Ordinal));
    }

    /// <summary>
    /// Files opened through Launchpad whose names match (holding the text, or by their initials or words run
    /// together, as <see cref="Match.Score"/> finds them), so anything opened lately is always a candidate.
    /// </summary>
    public static IEnumerable<string> PathsMatching(string typed)
    {
        string q = typed.Trim();
        if (q.Length == 0) return Array.Empty<string>();
        return _byKey.Keys.Where(k => k.Length > 2 && k[1] == ':' && Path.GetFileName(k) is { Length: > 0 } name
            && (name.Contains(q, StringComparison.OrdinalIgnoreCase) || Match.Score(q, NameKey.Of(name, true, pinyin: false)) >= Match.Proper));
    }

    public static bool IsRecent(string fileName)
    {
        lock (Gate) return Recent.Contains(fileName);
    }
}

internal static class Ranker
{
    private static readonly string[] GoodKinds = { ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".txt", ".md", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".heic" };
    private static readonly string[] JunkKinds = { ".dll", ".sys", ".tmp", ".log", ".cache", ".pyc", ".obj", ".pdb" };
    private static readonly string[] BuildFolders = { "bin", "obj", "build", "dist", "target" };

    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    /// <summary>Where Windows is, asked rather than taken to be C:\Windows.</summary>
    private static readonly string WindowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows) is { Length: > 0 } w ? w : @"C:\Windows";
    /// <summary>The Downloads folder, wherever it was moved to.</summary>
    internal static readonly string DownloadsFolder = Downloads();
    private static readonly string[] HomeFolders =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        DownloadsFolder,
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
    };

    /// <summary>The Downloads folder, wherever it was moved to (.NET has no name for it).</summary>
    private static string Downloads()
    {
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out nint path) == 0)
        {
            try
            {
                if (System.Runtime.InteropServices.Marshal.PtrToStringUni(path) is { Length: > 0 } found) return found;
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FreeCoTaskMem(path);
            }
        }
        return Path.Combine(Profile, "Downloads");
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.In, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid id, uint flags, nint token, out nint path);
    private static readonly string[] ProgramFolders =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Path.Combine(Profile, "AppData"),
    };

    /// <summary>
    /// The folders that keep clutter out, added to every query. Hidden and system files are left out
    /// after the results come back instead (see <see cref="SearchAsync"/>): Everything doesn't index
    /// attributes by default, and asking it for !attrib:H made a two-letter search take 1 to 1.5 s per query.
    /// </summary>
    public static string Exclusions(IEnumerable<string> skip)
    {
        string text = $"!\"{WindowsFolder.TrimEnd('\\')}\\\" !\"\\$Recycle.Bin\\\" !\"\\System Volume Information\\\" !\"\\AppData\\Local\\Temp\\\" !\"\\node_modules\\\" !\"\\.git\\\" !\"\\__pycache__\\\"";
        foreach (string folder in skip) text += $" !\"{folder.TrimEnd('\\')}\\\"";
        return text;
    }

    /// <summary>The This PC rows shown at first; Show more shows them all.</summary>
    public const int FirstRows = 15;

    /// <summary>
    /// Asks Everything for candidates three ways, and a fourth when needed (see <see cref="Queries"/>), then scores them by how well the name matches and by
    /// how the files are used, best first: not hidden or system files, not ones that have gone
    /// (Everything's index can lag behind a deletion), and not the paths in <paramref name="shownAbove"/>
    /// (the Launchpad section shows them already). The best <see cref="FirstRows"/> and one more, so
    /// Show more knows there are more; or, for Show more, all of them, up to 2,000 from each query
    /// instead of 200 (Everything takes no longer over them). Null when Everything isn't running. The
    /// queries take 6 to 40 ms each, the one anywhere in the name the longest, as Everything reads every name for it
    /// (12 Dec 2026), and are given up when the text changes. Everything after the queries runs off the window thread.
    /// </summary>
    /// <param name="skip">For the tests' --queries only: Everything's queries left out, one bit each, in the order below.</param>
    /// <param name="most">For the tests' --queries only: results asked of each query, instead of 200.</param>
    /// <param name="bar">For the search bar: files no one opens by hand are left out (see <see cref="Places.Never"/>), so they take none of the rows.</param>
    public static async Task<List<Ranked>?> SearchAsync(string typed, Settings settings, Func<bool> stale, IReadOnlySet<string>? shownAbove = null, bool all = false, int skip = 0, int most = 0, bool bar = false)
    {
        int max = all ? 2000 : most > 0 ? most : 200;
        List<Query> queries = Queries(typed, settings);
        if (queries.Count == 0) return new();
        // Settings may change this list while the ranking runs on another thread.
        string[] boost = settings.Boost.ToArray();
        Task<List<Hit>?> Ask(int n) =>
            (skip & (1 << n)) != 0 ? Task.FromResult<List<Hit>?>(new()) : Everything.QueryAsync(queries[n].Text, queries[n].Sort, max, stale);
        // The letters in order (the fourth) wait for the rest: see below.
        int first = Math.Min(queries.Count, InOrderQuery);
        List<Hit>?[] answers = await Task.WhenAll(Enumerable.Range(0, first).Select(Ask)).ConfigureAwait(false);
        if (answers.All(a => a == null)) return null;
        if (stale()) return new();
        Dictionary<string, Hit> pool = new(StringComparer.OrdinalIgnoreCase);
        foreach (List<Hit>? list in answers)
            foreach (Hit hit in list ?? new())
                pool.TryAdd(hit.FullPath, hit);
        // Files opened through Launchpad are candidates even when Everything didn't find them; they
        // were just found on the disk, so they skip the check below.
        HashSet<string> fromHistory = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Usage.PathsMatching(typed))
        {
            if (pool.ContainsKey(path)) continue;
            try
            {
                if (File.Exists(path)) pool[path] = new Hit(Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", false, File.GetLastWriteTime(path), 0);
                else if (Directory.Exists(path)) pool[path] = new Hit(Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", true, Directory.GetLastWriteTime(path), 0);
                else continue;
                fromHistory.Add(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        List<Ranked> ranked = new(pool.Count);
        foreach (Hit hit in pool.Values)
        {
            Ranked r = Score(hit, typed, boost);
            if (r.Match > 0 && !(bar && r.Never)) ranked.Add(r);
        }
        // The letters in order only when the rest found no more than the first rows of names that start with the text
        // or have a word that does: it brings names typed by their initials or words run together, which come below
        // those (Match 50 to 60), and it changed the first rows of 1 in 20 everyday words, for 15 ms and 45 ms of
        // Everything's processor time (12 Dec 2026). Files opened before come from the history whatever it finds.
        if (queries.Count > InOrderQuery && (all || ranked.Count(r => r.Match >= 65 && !r.Clutter) <= FirstRows))
        {
            List<Hit>? more = await Ask(InOrderQuery).ConfigureAwait(false);
            if (stale()) return new();
            foreach (Hit hit in more ?? new())
            {
                if (!pool.TryAdd(hit.FullPath, hit)) continue;
                Ranked r = Score(hit, typed, boost);
                if (r.Match > 0 && !(bar && r.Never)) ranked.Add(r);
            }
        }
        // Ties go to the shorter path.
        ranked = ranked.OrderByDescending(r => r.Score).ThenBy(r => r.Hit.FullPath.Length).ToList();
        bool Keep(Ranked r)
        {
            string path = r.Hit.FullPath;
            return (shownAbove == null || !shownAbove.Contains(path)) && (fromHistory.Contains(path) || Shows(path));
        }
        if (all)
        {
            // A disk lookup for each, on four threads. (Not PLINQ: it brings a library of its own.)
            bool[] keep = new bool[ranked.Count];
            int next = -1;
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                for (int i = Interlocked.Increment(ref next); i < keep.Length && !stale(); i = Interlocked.Increment(ref next)) keep[i] = Keep(ranked[i]);
            }))).ConfigureAwait(false);
            // Clutter after the rest, each in its order (OrderBy keeps it).
            return ranked.Where((_, i) => keep[i]).OrderBy(r => r.Clutter).ToList();
        }
        return FirstOf(ranked, Keep, stale);
    }

    /// <summary>One question to Everything: its name (for the tests), its text and its order.</summary>
    internal readonly record struct Query(string Name, string Text, int Sort);

    /// <summary>Where the letters-in-order query is among <see cref="Queries"/>, when there is one: asked last, and only when needed.</summary>
    private const int InOrderQuery = 3;

    /// <summary>The questions This PC asks Everything for what was typed, in order; none when nothing is left to find.</summary>
    internal static List<Query> Queries(string typed, Settings settings)
    {
        string words = Clean(typed);
        if (words.Length == 0) return new();
        string first = words.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        // Each word in quotes, so it is only ever text to find: unquoted, "content:" made Everything read
        // inside every file, and "size:", "dupe:" and the like started its other slow searches.
        string quoted = string.Join(' ', words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => $"\"{w}\""));
        string exclude = Exclusions(settings.Skip);
        string places = string.Join("|", new[] { Profile }.Concat(settings.Boost.ToArray()).Select(f => $"\"{f.TrimEnd('\\')}\\\""));
        List<Query> queries = new()
        {
            new("starts, by name", $"startwith:\"{first}\" {exclude}", Everything.SortName),
            new("starts, in Gu's folders, newest", $"startwith:\"{first}\" <{places}> {exclude}", Everything.SortModifiedNewest),
            new("anywhere, newest", $"{quoted} {exclude}", Everything.SortModifiedNewest),
            // No query for the most often opened (runcount:>0): left out, the first rows were the same in all 54
            // searches of the tests' --queries, and Everything did about 12% less work for each letter (7 Dec 2026).
            // Files opened through Launchpad still come from its history, and every hit's run count still counts.
        };
        if (InOrder(words) is { } pattern) queries.Add(new("letters in order from the start, newest", $"{pattern} {exclude}", Everything.SortModifiedNewest));
        return queries;
    }

    /// <summary>
    /// For one word of 3 or more Latin letters or digits, a letter among them, an Everything pattern for names that start with its first
    /// letter and hold the rest in order ("w*r*d*"), for files typed by their initials or their words run together
    /// ("wrd", "weeklyreport" for weekly_report_draft.txt; 12 Dec 2026, from Listary): the other queries only find
    /// names holding the text as it is. Everything finds names by their first letters quickly (about 10 to 20 ms,
    /// where a search anywhere in the name takes 30); <see cref="Match.Score"/> then keeps the names whose words
    /// start so and drops the rest. Null otherwise: two letters would bring nearly any name, and Everything has no
    /// pinyin (a pattern of the characters each letter may stand for took 140 to 270 ms).
    /// </summary>
    internal static string? InOrder(string words)
    {
        if (words.Length < 3 || !words.All(char.IsAsciiLetterOrDigit) || !words.Any(char.IsAsciiLetter)) return null;
        return string.Join('*', words.ToLowerInvariant().ToCharArray()) + "*";
    }

    /// <summary>
    /// The first rows, best first: up to <see cref="FirstRows"/> and one more, so Show more knows there are
    /// more, leaving out clutter (see <see cref="Ranked.Clutter"/>). When some was left out and the rows aren't
    /// full, one clutter row follows them, which the Launchpad and the bar never show among the first rows
    /// (see <see cref="FirstShown"/>, <see cref="ForBar"/>), so Show more stays. When nothing but clutter is
    /// found, it is the first rows, as before 6 Dec 2026. From the top until the rows are full: a few disk
    /// lookups (<paramref name="keep"/>, about 2 ms), not one for each of up to 800 candidates.
    /// </summary>
    internal static List<Ranked> FirstOf(IEnumerable<Ranked> ranked, Func<Ranked, bool> keep, Func<bool> stale)
    {
        List<Ranked> rows = new(FirstRows + 1), clutter = new(FirstRows + 1);
        foreach (Ranked r in ranked)
        {
            if (stale()) return new();
            if (r.Clutter)
            {
                // All the first rows while nothing else is found; one, to keep Show more, once something is.
                if (clutter.Count < (rows.Count == 0 ? FirstRows + 1 : 1) && keep(r)) clutter.Add(r);
                continue;
            }
            if (!keep(r)) continue;
            rows.Add(r);
            if (rows.Count > FirstRows) break;
        }
        if (rows.Count == 0) return clutter;
        if (rows.Count <= FirstRows && clutter.Count > 0) rows.Add(clutter[0]);
        return rows;
    }

    /// <summary>
    /// How many of the first rows the Launchpad shows before Show more: those before the clutter; none when
    /// there are only clutter rows and <paramref name="othersFound"/> (the Launchpad's items matched: "pwsh"
    /// finds PowerShell 7, not its files); the clutter itself only when nothing at all was found.
    /// </summary>
    public static int FirstShown(IReadOnlyList<Ranked> rows, bool othersFound = false)
    {
        int before = 0;
        while (before < rows.Count && !rows[before].Clutter) before++;
        if (before > 0) return Math.Min(before, FirstRows);
        return othersFound ? 0 : Math.Min(rows.Count, FirstRows);
    }

    /// <summary>
    /// The rows the search bar may show: all but the clutter; the clutter only when nothing at all was found (no item, no Settings page).
    /// Never those no one opens by hand (see <see cref="Places.Never"/>), whatever else is found.
    /// </summary>
    public static List<Ranked> ForBar(List<Ranked> rows, bool othersFound = false)
    {
        rows = rows.Where(r => !r.Never).ToList();
        return rows.Any(r => !r.Clutter) ? rows.Where(r => !r.Clutter).ToList() : othersFound ? new() : rows;
    }

    /// <summary>
    /// False for a hidden or system file or folder, and for one that is gone; true when its attributes
    /// can't be read for another reason (an offline drive, no access), as Everything listed it.
    /// </summary>
    private static bool Shows(string path)
    {
        try
        {
            return (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) == 0;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>Everything's own syntax characters would change the search, so they are left out.</summary>
    private static string Clean(string typed) =>
        string.Join(' ', new string(typed.Where(c => c is not ('"' or '<' or '>' or '|' or '!' or '*' or '?')).ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static Ranked Score(Hit hit, string typed, Settings settings) => Score(hit, typed, settings.Boost);

    private static Ranked Score(Hit hit, string typed, IEnumerable<string> boost)
    {
        NameKey key = NameKey.Of(hit.Name, !hit.IsFolder, pinyin: false);
        double match = Match.Score(typed, key, hit.Folder);
        string full = hit.FullPath;

        double you = Usage.You(full, typed) + Math.Min(0.3, hit.RunCount * 0.1);
        you = Math.Min(2, you);

        double recent;
        if (Usage.IsRecent(hit.Name)) recent = 0.6;
        else
        {
            TimeSpan age = DateTime.Now - hit.Modified;
            recent = hit.Modified.Date == DateTime.Today ? 0.4 : age.TotalDays < 7 ? 0.2 : age.TotalDays < 31 ? 0.1 : 0;
        }

        double place = 0;
        if (HomeFolders.Concat(boost).Any(f => Under(full, f))) place += 0.4;
        string[] parts = full.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        bool rare = ProgramFolders.Any(f => Under(full, f)) || parts.Any(p => BuildFolders.Contains(p, StringComparer.OrdinalIgnoreCase));
        if (rare) place -= 0.5;
        int depth = parts.Length - 1;
        if (depth > 5) place -= Math.Min(0.3, 0.05 * (depth - 5));

        double kind = 0;
        string ext = Path.GetExtension(hit.Name).ToLowerInvariant();
        if (hit.IsFolder || GoodKinds.Contains(ext)) kind = 0.2;
        else if (JunkKinds.Contains(ext)) kind = -0.4;
        // Opened, or in Gu's own or put-first folders: always kept, wherever it is.
        bool kept = you > 0 || recent >= 0.6 || Places.Own.Concat(boost).Any(f => Under(full, f));
        return new Ranked(hit, match, you, recent, place, kind, rare || kind < 0, !kept && Places.Clutter(full, hit.IsFolder), Places.Never(full, hit.IsFolder));
    }

    private static bool Under(string path, string folder) =>
        folder.Length > 0 && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}
