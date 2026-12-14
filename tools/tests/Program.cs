using Launchpad.Model;
using Launchpad.Search;

// Quick tests of the layout code (Board, Store, Match), without a window. One line per test, "ok" or
// "FAIL"; the exit code is the number that failed. Files go to a folder under %TEMP%, removed at the end.

int failed = 0, passed = 0;
System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

void Test(string name, Action body)
{
    try
    {
        body();
        passed++;
        Console.WriteLine($"  ok    {name}");
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"  FAIL  {name}: {e.Message}");
    }
}

static void Is<T>(T expected, T actual, string what)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: expected {expected}, got {actual}");
}

static void True(bool condition, string what)
{
    if (!condition) throw new Exception(what);
}

// Apps as Windows lists them: classic apps whose names are their ids.
static List<AppEntry> Apps(IEnumerable<string> names) => names.Select(n => new AppEntry(n, n, null)).ToList();
static string[] Names(string prefix, int count) => Enumerable.Range(0, count).Select(i => $"{prefix}{i:00}").ToArray();
static string Id(string name) => "app:" + name;
static string Show(IEnumerable<string> ids) => string.Join(" ", ids.Select(x => x.Replace("app:", "")));
static string Counts(Board b) => string.Join(" ", b.Layout.Pages.Select(p => p.Count));

// A first start: every app placed A to Z.
static Board Fresh(params string[] names)
{
    Board b = new(new Settings());
    b.Load(null, Apps(names));
    return b;
}

// A saved layout of pages of names, with these apps installed.
static Board Saved(string grid, string[][] pages, IEnumerable<string>? installed = null, Action<LayoutData>? more = null)
{
    LayoutData layout = new() { Grid = grid, Pages = pages.Select(p => p.Select(Id).ToList()).ToList() };
    more?.Invoke(layout);
    Board b = new(new Settings());
    b.Load(layout, Apps(installed ?? pages.SelectMany(p => p)));
    return b;
}

// --search words.txt: this PC's apps, read from Windows now, searched for each line of the file ("typed|wanted"),
// the first three found and how long a search takes. Prints to the console only; nothing is kept.
if (args.Length == 1 && args[0] == "--sites")
{
    // --sites: how long reading this PC's Chrome sites takes (History, Bookmarks, Favicons) and how many there are, for
    // the search bar's website guesses. Counts only: no site is printed.
    string? profile = Websites.Profile();
    if (profile == null)
    {
        Console.WriteLine("no Chrome profile found");
        return 1;
    }
    for (int round = 1; round <= 5; round++)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        Websites.Known known = Websites.Read(profile);
        watch.Stop();
        long kept = known.Sites.Sum(s => 2L * s.Text.Length + 40 + (s.Icon?.Length ?? 0)) + known.Hosts.Sum(h => 2L * h.Length + 40);
        Console.WriteLine($"round {round}: {watch.Elapsed.TotalMilliseconds:0} ms; {known.Sites.Count(s => !s.Text.Contains('/'))} sites and {known.Sites.Count(s => s.Text.Contains('/'))} addresses offered, {known.Sites.Count(s => s.Icon != null)} with icons, {known.Hosts.Count} sites known; about {kept / 1024} KB kept; {(GC.GetAllocatedBytesForCurrentThread() - before) / (1024 * 1024)} MB passed through");
    }
    Websites.Known all = Websites.Read(profile);
    System.Diagnostics.Stopwatch guesses = System.Diagnostics.Stopwatch.StartNew();
    int n = 0;
    foreach (string a in new[] { "gi", "go", "bi", "ba", "yo", "zh", "lo", "ch", "ma", "we" })
        for (int i = 0; i < 1000; i++, n++) Websites.For(a, all);
    Console.WriteLine($"a guess for each letter: {guesses.Elapsed.TotalMilliseconds * 1000 / n:0.0} µs");
    return 0;
}
if (args.Length == 1 && args[0] == "--verbs")
{
    // --verbs: the commands each Store app's own menu offers (as Explorer's right-click), and how long reading them takes.
    Thread reader = new(() =>
    {
        Guid iid = Launchpad.Model.Native.IidShellItem;
        System.Diagnostics.Stopwatch all = System.Diagnostics.Stopwatch.StartNew();
        int n = 0;
        foreach (AppEntry app in Launchpad.Model.Apps.Scan().Where(a => a.IsStore))
        {
            if (Launchpad.Model.Native.SHCreateItemFromParsingName("shell:AppsFolder\\" + app.Parsing, 0, ref iid, out nint p) != 0) continue;
            var item = (Launchpad.Model.Native.IShellItem)Launchpad.Model.Com.Wrap(p);
            System.Diagnostics.Stopwatch one = System.Diagnostics.Stopwatch.StartNew();
            List<string> verbs = Launchpad.Model.Apps.Verbs(item);
            n++;
            Console.WriteLine($"{one.ElapsedMilliseconds,4} ms  {app.Name}: {string.Join(", ", verbs)}");
            Launchpad.Model.Com.Release(item);
        }
        Console.WriteLine($"{n} Store apps, {all.ElapsedMilliseconds} ms in all (the scan included)");
    });
    reader.SetApartmentState(ApartmentState.STA);
    reader.Start();
    reader.Join();
    return 0;
}

if (args.Length == 2 && args[0] == "--files")
{
    // --files words.txt: This PC's first rows for each line, as the Launchpad shows them before Show more, and
    // how many of the first 15 candidates were left out as clutter (see Places). Prints to the console only.
    List<AppEntry> appsNow = new();
    Thread scan = new(() => appsNow = Launchpad.Model.Apps.Scan());
    scan.SetApartmentState(ApartmentState.STA);
    scan.Start();
    scan.Join();
    Places.SetApps(appsNow);
    Settings mine = new();
    try
    {
        mine = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Launchpad", "settings.json")), StoreJson.Default.Settings) ?? new();
    }
    catch (Exception)
    {
    }
    int searches = 0, shownRows = 0, before = 0, leftOut = 0, empty = 0;
    foreach (string q in File.ReadAllLines(args[1]).Select(l => l.Trim()).Where(l => l.Length > 0))
    {
        List<Ranked> all = Ranker.SearchAsync(q, mine, () => false, all: true).GetAwaiter().GetResult() ?? new();
        List<Ranked> first = Ranker.SearchAsync(q, mine, () => false).GetAwaiter().GetResult() ?? new();
        int shown = Ranker.FirstShown(first);
        // What the first 15 were before: the best 15 by score, clutter or not.
        List<Ranked> old = all.OrderByDescending(r => r.Score).ThenBy(r => r.Hit.FullPath.Length).Take(Ranker.FirstRows).ToList();
        searches++;
        shownRows += shown;
        before += old.Count;
        leftOut += old.Count(r => r.Clutter);
        if (shown == 0 || first.Take(shown).All(r => r.Clutter)) empty++;
        Console.WriteLine($"{q}: {shown} shown, {old.Count(r => r.Clutter)} of the old first {old.Count} left out");
        foreach (Ranked r in first.Take(shown)) Console.WriteLine($"    {r.Hit.FullPath}{(r.Clutter ? "   (clutter: nothing else found)" : "")}");
    }
    Console.WriteLine($"{searches} searches: {leftOut} of {before} old first rows ({100.0 * leftOut / Math.Max(1, before):0}%) left out; {shownRows} rows shown; {empty} found nothing but clutter");
    return 0;
}

if (args.Length == 2 && args[0] == "--everything")
{
    // --everything asks.txt: raw questions to Everything, one a line ("name|query" or "date|query", {x} standing for
    // This PC's exclusions), each timed as the middle of five tries after one, with how many results came (at most
    // 200) and the first three names. For trying out a new kind of query. Prints to the console only.
    if (!Everything.IsRunning)
    {
        Console.WriteLine("Everything isn't running");
        return 1;
    }
    string exclude = Ranker.Exclusions(new Settings().Skip);
    var lines = File.ReadAllLines(args[1]).Where(l => l.Contains('|')).Select(l => l.Split('|', 2))
        .Select(f => (Shown: $"{f[0]}|{f[1]}", Query: f[1].Replace("{x}", exclude), Sort: f[0] == "date" ? Everything.SortModifiedNewest : Everything.SortName)).ToList();
    int[] totals = new int[lines.Count];
    List<Hit>?[] found = lines.Select((l, i) =>
    {
        List<Hit>? hits = Everything.QueryAsync(l.Query, l.Sort, 200).GetAwaiter().GetResult();
        totals[i] = hits == null ? 0 : Everything.LastTotal;
        return hits;
    }).ToArray();
    // Eleven rounds, the lines taking turns, so a slower minute for Everything weighs on each alike.
    List<double>[] times = lines.Select(_ => new List<double>()).ToArray();
    for (int round = 0; round < 11; round++)
        for (int i = 0; i < lines.Count; i++)
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            Everything.QueryAsync(lines[i].Query, lines[i].Sort, 200).GetAwaiter().GetResult();
            times[i].Add(watch.Elapsed.TotalMilliseconds);
        }
    for (int i = 0; i < lines.Count; i++)
        Console.WriteLine($"{times[i].Order().ElementAt(5),6:0.0} ms {(found[i] == null ? "no answer" : $"{totals[i],7} found"),-13} {lines[i].Shown}   {string.Join(", ", (found[i] ?? new()).Take(3).Select(h => h.Name))}");
    return 0;
}

if (args.Length == 2 && args[0] == "--timing")
{
    // --timing words.txt: how long This PC takes for each line, the whole search and each query to Everything alone,
    // the middle of five tries after one to warm Everything's cache. Prints to the console only.
    List<AppEntry> appsNow = new();
    Thread scan = new(() => appsNow = Launchpad.Model.Apps.Scan());
    scan.SetApartmentState(ApartmentState.STA);
    scan.Start();
    scan.Join();
    Places.SetApps(appsNow);
    Settings mine = new();
    try
    {
        mine = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Launchpad", "settings.json")), StoreJson.Default.Settings) ?? new();
    }
    catch (Exception)
    {
    }
    if (Ranker.SearchAsync("test", mine, () => false).GetAwaiter().GetResult() == null)
    {
        Console.WriteLine("Everything isn't running");
        return 1;
    }
    static double Middle(Func<double> once)
    {
        once();
        double[] tries = Enumerable.Range(0, 5).Select(_ => once()).OrderBy(t => t).ToArray();
        return tries[2];
    }
    static double Ms(Func<Task> run)
    {
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        run().GetAwaiter().GetResult();
        return watch.Elapsed.TotalMilliseconds;
    }
    Dictionary<string, List<double[]>> byKind = new();
    foreach (string q in File.ReadAllLines(args[1]).Select(l => l.Trim()).Where(l => l.Length > 0))
    {
        List<Ranker.Query> asks = Ranker.Queries(q, mine);
        // Each query as asked, then each one sorted newest first again by name, to see what the date order costs.
        asks.AddRange(asks.Where(a => a.Sort != Everything.SortName).Select(a => a with { Name = a.Name + ", by name instead", Sort = Everything.SortName }).ToList());
        double whole = Middle(() => Ms(() => Ranker.SearchAsync(q, mine, () => false)));
        double[] each = asks.Select(a => Middle(() => Ms(() => Everything.QueryAsync(a.Text, a.Sort, 200)))).ToArray();
        // Launchpad's own part: scoring what the queries brought, alone.
        List<Hit> pool = Ranker.Queries(q, mine).SelectMany(a => Everything.QueryAsync(a.Text, a.Sort, 200).GetAwaiter().GetResult() ?? new())
            .DistinctBy(h => h.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
        double scoring = Middle(() => Ms(() => { foreach (Hit h in pool) Ranker.Score(h, q, mine); return Task.CompletedTask; }));
        int[] counts = asks.Select(a => Everything.QueryAsync(a.Text, a.Sort, 200).GetAwaiter().GetResult()?.Count ?? -1).ToArray();
        Console.WriteLine($"{q,-12} {whole,6:0.0} ms in all, scoring {pool.Count} {scoring:0.0}; {string.Join("; ", asks.Select((a, i) => $"{a.Name} {each[i]:0.0} ({counts[i]})"))}");
        string kind = q.Any(NameKey.IsChinese) ? "Chinese" : q.Length <= 2 ? "two letters" : "three or more";
        if (!byKind.TryGetValue(kind, out List<double[]>? list)) byKind[kind] = list = new();
        list.Add(each.Prepend(whole).ToArray());
    }
    foreach ((string kind, List<double[]> rows) in byKind)
        Console.WriteLine($"{kind} ({rows.Count}): {rows.Average(r => r[0]):0.0} ms in all, slowest {rows.Max(r => r[0]):0.0}; each query {string.Join(", ", Enumerable.Range(1, rows[0].Length - 1).Select(i => $"{rows.Average(r => r[i]):0.0}"))} ms");
    return 0;
}

if (args.Length == 2 && args[0] == "--queries")
{
    // --queries words.txt: what each of This PC's three queries to Everything costs and brings (7 Dec 2026). For each
    // line, the first rows as the Launchpad shows them, then again with each query left out: how many searches' first
    // rows change, and Everything's own processor time for each query alone. Prints to the console only.
    List<AppEntry> appsNow = new();
    Thread scan = new(() => appsNow = Launchpad.Model.Apps.Scan());
    scan.SetApartmentState(ApartmentState.STA);
    scan.Start();
    scan.Join();
    Places.SetApps(appsNow);
    Settings mine = new();
    try
    {
        mine = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Launchpad", "settings.json")), StoreJson.Default.Settings) ?? new();
    }
    catch (Exception)
    {
    }
    // The search client in this session; Everything's service (session 0) can't be read and answers no queries.
    int session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
    System.Diagnostics.Process? everything = System.Diagnostics.Process.GetProcessesByName("Everything").Concat(System.Diagnostics.Process.GetProcessesByName("Everything64")).FirstOrDefault(p => p.SessionId == session);
    if (everything == null || Ranker.SearchAsync("test", mine, () => false).GetAwaiter().GetResult() == null)
    {
        Console.WriteLine("Everything isn't running");
        return 1;
    }
    double Cpu()
    {
        everything.Refresh();
        return everything.TotalProcessorTime.TotalMilliseconds;
    }
    // Each query by its name, as Ranker.Queries makes them (the fourth only for one word of 3 or more letters).
    List<string> names = new();
    Dictionary<string, (double Cpu, double Wall, int Asked, int Changes, int LostFirst)> by = new();
    string[] words = File.ReadAllLines(args[1]).Select(l => l.Trim()).Where(l => l.Length >= 2).ToArray();
    List<string> Firsts(string q, int skip)
    {
        List<Ranked> rows = Ranker.SearchAsync(q, mine, () => false, skip: skip).GetAwaiter().GetResult() ?? new();
        return rows.Take(Ranker.FirstShown(rows)).Select(r => r.Hit.FullPath).ToList();
    }
    foreach (string q in words)
    {
        // Twice first, so each word's results are in Everything's cache equally for every pass below.
        Firsts(q, 0);
        List<string> full = Firsts(q, 0);
        List<string> notes = new();
        List<Ranker.Query> asked = Ranker.Queries(q, mine);
        int all = (1 << asked.Count) - 1;
        for (int k = 0; k < asked.Count; k++)
        {
            string name = asked[k].Name;
            if (!names.Contains(name)) names.Add(name);
            (double Cpu, double Wall, int Asked, int Changes, int LostFirst) s = by.GetValueOrDefault(name);
            s.Asked++;
            List<string> without = Firsts(q, 1 << k);
            if (!without.SequenceEqual(full))
            {
                s.Changes++;
                if (without.FirstOrDefault() != full.FirstOrDefault()) s.LostFirst++;
                notes.Add($"without {k + 1}: {full.Except(without).Count()} of {full.Count} rows gone");
            }
            double before = Cpu();
            System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
            Ranker.SearchAsync(q, mine, () => false, skip: all & ~(1 << k)).GetAwaiter().GetResult();
            s.Wall += t.Elapsed.TotalMilliseconds;
            s.Cpu += Cpu() - before;
            by[name] = s;
        }
        Console.WriteLine($"{q,-10} {full.Count} first rows; {(notes.Count == 0 ? "each query can go alone" : string.Join("; ", notes))}");
    }
    foreach (string name in names)
    {
        var s = by[name];
        Console.WriteLine($"query {names.IndexOf(name) + 1} ({name}): asked in {s.Asked} of {words.Length} searches; Everything {s.Cpu / s.Asked:0.0} ms of processor time a search, {s.Wall / s.Asked:0.0} ms to answer; left out, the first rows change in {s.Changes} (the first row in {s.LostFirst})");
    }
    // Fewer results asked of each query: Everything's processor time, and how many searches' first rows change from 200
    // each. (A fourth query, for the most often opened, changed no first rows in 54 searches and went, 7 Dec 2026.)
    foreach (int most in new[] { 200, 100, 50 })
    {
        double used = 0;
        int changed = 0;
        foreach (string q in words)
        {
            List<string> full = Firsts(q, 0);
            double before = Cpu();
            List<Ranked> rows = Ranker.SearchAsync(q, mine, () => false, most: most).GetAwaiter().GetResult() ?? new();
            used += Cpu() - before;
            if (!rows.Take(Ranker.FirstShown(rows)).Select(r => r.Hit.FullPath).SequenceEqual(full)) changed++;
        }
        Console.WriteLine($"{most} results a query: Everything {used / words.Length:0.0} ms of processor time a search; the first rows change in {changed} of {words.Length} searches");
    }
    return 0;
}

if (args.Length == 2 && args[0] == "--search")
{
    List<AppEntry> listed = new();
    Thread reader = new(() => listed = Launchpad.Model.Apps.Scan());
    reader.SetApartmentState(ApartmentState.STA);
    reader.Start();
    reader.Join();
    Board pc = new(new Settings());
    pc.Load(null, listed);
    // This PC as the bar asks it: this PC's own Search settings (read, never written), Everything if it runs.
    Settings asked = new();
    try
    {
        asked = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Launchpad", "settings.json")), StoreJson.Default.Settings) ?? new();
    }
    catch (Exception)
    {
    }
    int first = 0, total = 0, barFirst = 0, barInView = 0;
    foreach (string line in File.ReadAllLines(args[1]).Where(l => l.Contains('|')))
    {
        string[] f = line.Split('|');
        List<Item> found = LocalSearch.Find(pc, f[0], 6, out int proper);
        bool ok = found.Count > 0 && found[0].Name == f[1];
        first += ok ? 1 : 0;
        total++;
        Console.WriteLine($"{(ok ? "ok  " : "MISS")} {f[0],-14} {string.Join(", ", found.Take(3).Select((i, n) => i.Name + (n < proper ? "" : " (guess)")))}");
        // The bar's rows, as SearchBar.Render lays them out.
        List<LocalSearch.Found> local = LocalSearch.Weighed(pc, f[0], 12, folders: false);
        List<Launchpad.Search.SettingsPages.Found> pages = Launchpad.Search.SettingsPages.Weighed(f[0], 5);
        HashSet<string> above = new(local.Where(l => l.Item.Path != null).Select(l => l.Item.Path!), StringComparer.OrdinalIgnoreCase);
        List<Ranked> files = Ranker.ForBar(Ranker.SearchAsync(f[0], asked, () => false, above, bar: true).GetAwaiter().GetResult() ?? new(), local.Count > 0 || pages.Count > 0);
        List<BarRows.Candidate> candidates = new();
        for (int i = 0; i < local.Count; i++) candidates.Add(new(BarRows.From.Local, i, local[i].Match, local[i].Use));
        for (int i = 0; i < pages.Count; i++) candidates.Add(new(BarRows.From.Settings, i, pages[i].Match, pages[i].Use));
        for (int i = 0; i < files.Count; i++) candidates.Add(new(BarRows.From.Pc, i, files[i].Match, files[i].You + files[i].Recent, files[i].Weak, files[i].Clutter));
        List<(string Name, string Shown)> bar = BarRows.Order(false, candidates)
            .Select(r => r.Source switch
            {
                BarRows.From.Local => (local[r.Index].Item.Name, local[r.Index].Item.Name + (local[r.Index].Match >= Match.Proper ? "" : " (guess)")),
                BarRows.From.Settings => (pages[r.Index].Page.Name, "Settings: " + pages[r.Index].Page.En + (pages[r.Index].Match >= Match.Proper ? "" : " (guess)")),
                _ => (files[r.Index].Hit.Name, "file: " + files[r.Index].Hit.Name + (files[r.Index].Clutter ? " (left out)" : files[r.Index].Weak ? " (rare place)" : "")),
            }).ToList();
        int at = bar.FindIndex(b => b.Name == f[1] || b.Shown == "Settings: " + f[1]);
        bool barOk = at == 0;
        barFirst += barOk ? 1 : 0;
        barInView += at >= 0 && at < BarRows.InView ? 1 : 0;
        Console.WriteLine($"     bar {(barOk ? "ok  " : "MISS")} {(at < 0 ? "not listed" : $"row {at + 1}")} of {bar.Count}: {string.Join(" | ", bar.Take(BarRows.InView).Select(b => b.Shown))}{(bar.Count > BarRows.InView ? $" | ... {bar.Count - BarRows.InView} more" : "")}");
    }
    Console.WriteLine($"in the search bar: {barFirst} of {total} first, {barInView} in view, after the web search{(Everything.IsRunning ? "" : " (Everything isn't running: no files)")}");
    // Everyday short searches: the first result as the name alone ranked it before other names and loose matches.
    string[] everyday = { "se", "po", "wi", "mi", "no", "ca", "te", "gi", "vi", "of", "st", "ph", "ch", "ws", "py",
        "set", "pow", "win", "mic", "not", "cal", "ter", "git", "vis", "off", "sto", "pho", "cha", "wsl", "pyt" };
    List<string> changed = new();
    foreach (string t in everyday)
    {
        Item? before = pc.Items.Values.Where(i => pc.AllPlacedIds().Contains(i.Id) && i.Kind != ItemKind.Folder)
            .Select(i => (Item: i, Score: Match.Score(t, i.Key))).Where(h => h.Score > 0)
            .OrderByDescending(h => h.Score).ThenBy(h => h.Item.Name.Length).Select(h => h.Item).FirstOrDefault();
        Item? now = LocalSearch.Find(pc, t, 6, folders: false).FirstOrDefault();
        if (before?.Id != now?.Id) changed.Add($"{t}: {before?.Name} -> {now?.Name}");
    }
    Console.WriteLine($"everyday searches whose first result changed: {changed.Count} of {everyday.Length} {string.Join("; ", changed)}");
    System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
    string[] typing = { "c", "ch", "chr", "chro", "chrom", "chrome", "v", "vs", "vsc", "vsco", "vscod", "vscode", "e", "ex", "exe", "exel", "计", "计算", "j", "ji", "jis", "jisu" };
    for (int i = 0; i < 50; i++) foreach (string t in typing) LocalSearch.Find(pc, t, 6);
    Console.WriteLine($"{first} of {total} first; {listed.Count} apps; a search {timer.Elapsed.TotalMilliseconds / (50 * typing.Length):0.00} ms on average");
    return 0;
}

Console.WriteLine("Placing");
Test("the first start puts every app A to Z, Chinese names by their pinyin", () =>
{
    Board b = Fresh("Zeta", "alpha", "微信", "Beta");
    Is("alpha Beta 微信 Zeta", Show(b.Layout.Pages[0]), "order");
    True(!b.Layout.New.Any(), "none of them is new");
});
Test("pages fill in order, 35 to a page", () => Is("35 5", Counts(Fresh(Names("A", 40))), "pages"));
Test("an app installed later goes to the end of the last page and is new", () =>
{
    string[] names = Names("A", 40);
    Board b = Fresh(names);
    b.Merge(Apps(names.Append("Late")));
    Is(Id("Late"), b.Layout.Pages[^1][^1], "last item");
    True(b.IsNew(Id("Late")), "it is new");
    b.Merge(Apps(names.Append("Late")));
    Is(1, b.Layout.New.Count, "read again, it is new once");
    True(b.Opened(Id("Late")) && !b.IsNew(Id("Late")), "opened, it isn't new any more");
    True(!b.Opened(Id("Late")), "and opening it again changes nothing");
});
Test("on a full last page, a new app starts a new page", () =>
{
    string[] names = Names("A", 35);
    Board b = Fresh(names);
    b.Merge(Apps(names.Append("Late")));
    Is("35 1", Counts(b), "pages");
});
Test("an app put on a full page pushes that page's last item to the start of the next", () =>
{
    Board b = Fresh(Names("A", 40));
    b.Take(Id("A39"));
    b.Insert(0, 0, Id("A39"));
    Is(Id("A39"), b.Layout.Pages[0][0], "first on page 1");
    Is(Id("A34"), b.Layout.Pages[1][0], "first on page 2");
    Is("35 5", Counts(b), "pages");
});
Test("an app dragged from a full page to a later one: the icons after it move forward, and it goes where it was let go", () =>
{
    Board b = Fresh(Names("A", 100));
    b.Lift(Id("A05"));
    Is("35 35 29", Counts(b), "while held");
    Is(Id("A35"), b.Layout.Pages[0][^1], "page 2's first, now last on page 1");
    b.Insert(1, 10, Id("A05"));
    Is("35 35 30", Counts(b), "let go");
    Is(Id("A05"), b.Layout.Pages[1][10], "where it was let go");
    Is(Id("A70"), b.Layout.Pages[2][0], "page 2's last pushed on");
});
Test("an app dragged and let go on its own page: every page as it was", () =>
{
    Board b = Fresh(Names("A", 100));
    string before = string.Join(" | ", b.Layout.Pages.Select(Show));
    b.Lift(Id("A05"));
    b.Insert(0, 5, Id("A05"));
    Is(before, string.Join(" | ", b.Layout.Pages.Select(Show)), "pages");
});
Test("an app picked up and held on its own page: nothing moves on the next page; let go there, every page as it was", () =>
{
    Board b = Fresh(Names("A", 100));
    string before = string.Join(" | ", b.Layout.Pages.Select(Show));
    bool[] full = b.Pick(Id("A05"));
    Is("34 35 30", Counts(b), "while held on its own page");
    Is(Id("A35"), b.Layout.Pages[1][0], "page 2's first stays first");
    b.Insert(0, 20, Id("A05"));
    Is("35 35 30", Counts(b), "let go");
    Is(Id("A35"), b.Layout.Pages[1][0], "page 2's first never moved");
    Is(Id("A05"), b.Layout.Pages[0][20], "where it was let go");
    Board c = Fresh(Names("A", 100));
    full = c.Pick(Id("A05"));
    c.Insert(0, 5, Id("A05"));
    Is(before, string.Join(" | ", c.Layout.Pages.Select(Show)), "let go where it was: as before");
});
Test("an app picked up, taken to the next page and back: the icons after it move forward, then back", () =>
{
    Board b = Fresh(Names("A", 100));
    bool[] full = b.Pick(Id("A05"));
    List<List<string>> open = b.CopyPages();
    b.CloseUpAfter(full);
    Is("35 35 29", Counts(b), "away from its page");
    Is(Id("A35"), b.Layout.Pages[0][^1], "page 2's first, now last on page 1");
    b.SetPages(open);
    Is("34 35 30", Counts(b), "back on its page");
    Is(Id("A35"), b.Layout.Pages[1][0], "page 2's first back in its place");
    b.CloseUpAfter(full);
    b.Insert(1, 10, Id("A05"));
    Is("35 35 30", Counts(b), "let go on page 2");
    Is(Id("A05"), b.Layout.Pages[1][10], "where it was let go");
});
Test("an app put into a folder: the icons after it move forward across pages", () =>
{
    Board b = Fresh(Names("A", 40));
    b.Lift(Id("A05"));
    b.Combine(Id("A01"), Id("A05"));
    Is("35 4", Counts(b), "dragged onto another");
    Is(Id("A35"), b.Layout.Pages[0][^1], "last on page 1");
    Board c = Fresh(Names("A", 40));
    c.Combine(Id("A01"), Id("A05"));
    Is("35 4", Counts(c), "combined straight away");
    c.Combine("folder:1", Id("A10"));
    Is("35 3", Counts(c), "onto a folder");
});
Test("a page with room keeps it when an app leaves the full page before it", () =>
{
    Board b = Saved("standard", new[] { Names("A", 35), Names("B", 20), Names("C", 5) });
    b.Lift(Id("A00"));
    b.Insert(2, 0, Id("A00"));
    Is("35 19 6", Counts(b), "pages");
    Is(Id("B00"), b.Layout.Pages[0][^1], "last on page 1");
});
Test("while an app is held the pages keep their number, an emptied one too", () =>
{
    Board b = Saved("standard", new[] { Names("A", 35), Names("B", 1), Names("C", 5) });
    b.Lift(Id("A00"));
    Is("35 0 5", Counts(b), "while held");
    b.Insert(2, 0, Id("A00"));
    Is("35 6", Counts(b), "let go");
});
Test("an empty folder removed: the icons after it move forward", () =>
{
    Board b = Fresh(Names("A", 40));
    string folder = b.NewFolder(1);
    b.Lift(folder);
    b.Insert(0, 0, folder);
    Is("35 6", Counts(b), "the folder first on page 1");
    b.Dissolve(folder);
    Is("35 5", Counts(b), "pages");
    Is(Id("A34"), b.Layout.Pages[0][^1], "last on page 1");
});
Test("a page left empty goes; one page always stays", () =>
{
    Board b = Fresh(Names("A", 37));
    b.Take(Id("A35"));
    b.Take(Id("A36"));
    b.Normalize();
    Is("35", Counts(b), "pages");
    foreach (string id in b.Layout.Pages[0].ToList()) b.Take(id);
    b.Normalize();
    Is("0", Counts(b), "pages");
});

Console.WriteLine("Folders");
Test("one app dropped on another: a folder called Folder in the target's place", () =>
{
    Board b = Fresh("A", "B", "C", "D");
    string? folder = b.Combine(Id("B"), Id("D"));
    Is("folder:1", folder, "folder");
    Is("A folder:1 C", Show(b.Layout.Pages[0]), "page");
    Is("B D", Show(b.Folder("folder:1")!.Items), "inside");
    Is("Folder", b.Folder("folder:1")!.Name, "name");
    Is("Folder", b.Get("folder:1")!.Name, "shown name");
});
Test("an app dropped on a folder joins it at the end; a folder can't go into a folder", () =>
{
    Board b = Fresh("A", "B", "C", "D");
    b.Combine(Id("B"), Id("D"));
    Is("folder:1", b.Combine("folder:1", Id("A")), "joined");
    Is("B D A", Show(b.Folder("folder:1")!.Items), "inside");
    Is("folder:1 C", Show(b.Layout.Pages[0]), "page");
    b.Combine(Id("C"), Id("A"));
    Is(null, b.Combine(Id("C"), "folder:1"), "folder into folder");
});
Test("a folder left with one app gives way to it, in the folder's place", () =>
{
    Board b = Fresh("A", "B", "C", "D");
    b.Combine(Id("B"), Id("D"));
    b.Take(Id("B"));
    Is("A D C", Show(b.Layout.Pages[0]), "page");
    True(b.Folder("folder:1") == null && b.Get("folder:1") == null, "the folder is gone");
});
Test("Remove folder puts its apps where it was", () =>
{
    Board b = Fresh("A", "B", "C", "D");
    b.Combine(Id("B"), Id("D"));
    b.Dissolve("folder:1");
    Is("A B D C", Show(b.Layout.Pages[0]), "page");
});
Test("a new folder from the menu goes to the end of the page, empty", () =>
{
    Board b = Fresh("A", "B");
    string id = b.NewFolder(0);
    Is($"A B {id}", Show(b.Layout.Pages[0]), "page");
    Is(0, b.Folder(id)!.Items.Count, "inside");
});
Test("a folder's name changes; an empty one is ignored", () =>
{
    Board b = Fresh("A", "B");
    b.Combine(Id("A"), Id("B"));
    b.SetName("folder:1", " Games ");
    b.SetName("folder:1", "");
    Is("Games", b.Get("folder:1")!.Name, "name");
});

Console.WriteLine("Hiding, removing, renaming");
Test("hiding an app on a full page closes the gap from the page after", () =>
{
    Board b = Fresh(Names("A", 40));
    b.Hide(Id("A05"));
    Is("35 4", Counts(b), "pages");
    Is(Id("A35"), b.Layout.Pages[0][^1], "last on page 1");
    Is(1, b.HiddenCount, "hidden");
});
Test("a page that wasn't full keeps its room when one after it closes up", () =>
{
    Board b = Saved("standard", new[] { Names("A", 20), Names("B", 35), Names("C", 5) });
    b.Hide(Id("B00"));
    Is("20 35 4", Counts(b), "pages");
    Is(Id("C00"), b.Layout.Pages[1][^1], "last on page 2");
});
Test("an app shown again goes to the end, and isn't new", () =>
{
    Board b = Fresh(Names("A", 40));
    b.Hide(Id("A05"));
    b.Unhide(Id("A05"));
    Is(Id("A05"), b.Layout.Pages[^1][^1], "last item");
    Is(0, b.HiddenCount, "hidden");
    True(!b.IsNew(Id("A05")), "not new");
});
Test("hiding or removing a new app takes its dot away", () =>
{
    Board b = Fresh("A");
    b.Merge(Apps(new[] { "A", "B", "C" }));
    b.Hide(Id("B"));
    b.Remove(Id("C"));
    Is(0, b.Layout.New.Count, "new");
});
Test("a removed app stays out when Windows lists it again", () =>
{
    Board b = Fresh("A", "B", "C");
    b.Remove(Id("B"));
    b.Merge(Apps(new[] { "A", "B", "C" }));
    Is("A C", Show(b.Layout.Pages[0]), "page");
    True(b.Layout.Removed.Contains(Id("B")), "listed as removed");
});
Test("a new name shows; an empty one brings Windows' back", () =>
{
    Board b = Fresh("A");
    b.SetName(Id("A"), "Mine");
    Is("Mine", b.Get(Id("A"))!.Name, "renamed");
    b.SetName(Id("A"), "");
    Is("A", b.Get(Id("A"))!.Name, "back");
    True(!b.Layout.Custom.ContainsKey(Id("A")), "nothing kept for it");
});
Test("a file added twice is there once", () =>
{
    Board b = Fresh("A");
    string path = Path.Combine(Path.GetTempPath(), "no such file 7f3a.txt");
    string id = b.Add(path);
    b.Add(path);
    Is($"A {id}", Show(b.Layout.Pages[0]), "page");
    True(b.Get(id)!.Missing, "a file that isn't there shows faded");
    Is("no such file 7f3a.txt", b.Get(id)!.Name, "name");
});

Console.WriteLine("Grids");
Test("a larger grid fills the room it makes, but not a page that had room", () =>
{
    Board b = Saved("standard", new[] { Names("A", 20), Names("B", 35), Names("C", 5) });
    b.SetGrid("dense");
    Is("20 40", Counts(b), "pages");
});
Test("a smaller grid moves each page's overflow to the start of the next", () =>
{
    Board b = Saved("dense", new[] { Names("A", 48), Names("B", 10) });
    b.SetGrid("standard");
    Is("35 23", Counts(b), "pages");
    Is(Id("A35"), b.Layout.Pages[1][0], "first on page 2");
});

Console.WriteLine("Apps that leave and come back");
Test("an app Windows doesn't list for now keeps its place, faded", () =>
{
    Board b = Fresh("A", "B", "C");
    b.Merge(Apps(new[] { "A", "C" }));
    Is("A B C", Show(b.Layout.Pages[0]), "page");
    True(b.Get(Id("B"))!.Missing, "faded");
    b.Merge(Apps(new[] { "A", "B", "C" }));
    True(!b.Get(Id("B"))!.Missing, "back to full");
});
Test("an app that comes back goes between its old neighbours, not new", () =>
{
    Board b = Saved("standard", new[] { new[] { "A", "B", "C" } }, new[] { "A", "B", "C", "X" }, layout =>
        layout.Gone[Id("X")] = new GonePlace { Time = DateTimeOffset.Now.ToUnixTimeMilliseconds(), Page = 0, Index = 1, Prev = new() { Id("A") }, Next = new() { Id("B") } });
    Is("A X B C", Show(b.Layout.Pages[0]), "page");
    True(!b.IsNew(Id("X")), "not new");
    True(!b.Layout.Gone.ContainsKey(Id("X")), "its old place is forgotten");
});
Test("one that was hidden comes back hidden", () =>
{
    Board b = Saved("standard", new[] { new[] { "A" } }, new[] { "A", "X" }, layout =>
        layout.Gone[Id("X")] = new GonePlace { Time = DateTimeOffset.Now.ToUnixTimeMilliseconds(), Hidden = true });
    Is("A", Show(b.Layout.Pages[0]), "page");
    Is(1, b.HiddenCount, "hidden");
});
Test("one that was in a folder goes back into it, where it was", () =>
{
    Board b = Saved("standard", new[] { new[] { "A", "folder:1" } }, new[] { "A", "B", "C", "X" }, layout =>
    {
        layout.Pages[0][1] = "folder:1";
        layout.Folders["folder:1"] = new FolderData { Name = "Work", Items = new() { Id("B"), Id("C") } };
        layout.Gone[Id("X")] = new GonePlace { Time = DateTimeOffset.Now.ToUnixTimeMilliseconds(), Folder = "folder:1", FolderName = "Work", FolderIndex = 1, Partner = Id("B") };
    });
    Is("B X C", Show(b.Folder("folder:1")!.Items), "inside");
    Is("A folder:1", Show(b.Layout.Pages[0]), "page");
});
Test("a place left more than 30 days ago is forgotten: the app joins the end", () =>
{
    Board b = Saved("standard", new[] { new[] { "A", "B", "C" } }, new[] { "A", "B", "C", "X" }, layout =>
        layout.Gone[Id("X")] = new GonePlace { Time = DateTimeOffset.Now.AddDays(-31).ToUnixTimeMilliseconds(), Page = 0, Index = 1, Prev = new() { Id("A") }, Next = new() { Id("B") } });
    Is("A B C X", Show(b.Layout.Pages[0]), "page");
});

Console.WriteLine("Undo and saving");
Test("Undo puts back exactly what was there", () =>
{
    Board b = Fresh(Names("A", 40));
    b.Combine(Id("A01"), Id("A02"));
    string before = b.Snapshot();
    b.Hide(Id("A05"));
    b.Remove(Id("A06"));
    b.Restore(before);
    Is(before, b.Snapshot(), "layout");
    Is("Folder", b.Get("folder:1")!.Name, "the folder's name");
});
string dir = Path.Combine(Path.GetTempPath(), "launchpad-layout-tests-" + Environment.ProcessId);
Store.Init(dir);
Test("a layout saved and read back is the same, new apps and all", () =>
{
    Board b = Fresh(Names("A", 40));
    b.Merge(Apps(Names("A", 40).Append("Late")));
    b.Combine(Id("A01"), Id("A02"));
    b.SetName(Id("A03"), "Mine");
    Store.SaveLayout(b.Layout);
    LayoutData read = Store.LoadLayout()!;
    Is(b.Snapshot(), System.Text.Json.JsonSerializer.Serialize(read, StoreJson.Default.LayoutData), "layout");
    Is(Id("Late"), read.New.Single(), "new");
});
Test("an unreadable layout falls back to the newest backup", () =>
{
    Store.Init(Path.Combine(dir, "backups test"));
    Board first = Fresh("A", "B");
    Store.SaveLayout(first.Layout);
    Board second = Fresh("A", "B", "C");
    Store.SaveLayout(second.Layout, forceBackup: true);
    Is(1, Store.Backups().Count, "backups");
    File.WriteAllText(Path.Combine(dir, "backups test", "layout.json"), "{ not json");
    LayoutData? read = Store.LoadLayout();
    Is("A B", Show(read!.Pages[0]), "read from the backup");
    True(PersonalApps.ThisApp.Logged.Any(l => l.StartsWith("layout unreadable")), "logged");
});
Test("the apps as last read are kept for the next start, and an old or damaged list isn't used", () =>
{
    string folder = Path.Combine(dir, "apps test");
    Store.Init(folder);
    Is(null, Store.LoadApps(), "nothing kept yet: the Apps folder is read first");
    List<AppEntry> apps = new() { new("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "计算器", null), new(@"C:\Tools\tool.exe", "Tool", @"C:\Tools\tool.exe") { File = @"C:\Tools\tool.exe" } };
    Store.SaveApps(apps, new() { ["计算器"] = new[] { "ji", "suan", "qi" } }, now: true);
    AppsData read = Store.LoadApps()!;
    True(apps.SequenceEqual(read.Apps), "the same apps, with their files");
    Is("ji suan qi", string.Join(" ", read.Pinyin["计算器"]), "pinyin");
    string file = Path.Combine(folder, "apps.json");
    File.WriteAllText(file, File.ReadAllText(file).Replace("\"version\": 1", "\"version\": 0"));
    Is(null, Store.LoadApps(), "another version");
    File.WriteAllText(file, "{ not json");
    Is(null, Store.LoadApps(), "damaged");
    File.WriteAllText(file, "{ \"version\": 1, \"apps\": [ { \"parsing\": \"\", \"name\": \"x\" } ] }");
    Is(null, Store.LoadApps(), "no usable app");
    Store.Init(dir);
});
Test("a Chinese name's pinyin kept from before needs no dictionary; only names in use are kept again", () =>
{
    NameKey.ReleaseDictionary();
    NameKey.TakeLoadedSinceTrim();
    // Made-up pinyin, so it is clear the kept one was used.
    NameKey.Remember(new() { ["测验"] = new[] { "ab", "cd" }, ["未用"] = new[] { "wei", "yong" }, ["坏"] = new[] { "a", "b" } });
    Is("abcd", NameKey.Of("测验", false).Pinyin, "kept pinyin");
    True(!NameKey.TakeLoadedSinceTrim(), "dictionary not loaded");
    Is("huai", NameKey.Of("坏", false).Pinyin, "a kept entry of the wrong length is worked out again");
    Dictionary<string, string[]> again = NameKey.Remembered();
    True(again.ContainsKey("测验") && again.ContainsKey("坏") && !again.ContainsKey("未用"), "kept: " + string.Join(" ", again.Keys));
    NameKey.ReleaseDictionary();
});
Test("the old picks.csv, which held what was typed, goes when Launchpad starts", () =>
{
    string folder = Path.Combine(dir, "picks test");
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder, "picks.csv"), "2026-11-27 16:04:00,\"rep\",pc,0");
    Store.Init(folder);
    True(!File.Exists(Path.Combine(folder, "picks.csv")), "picks.csv deleted");
});
Test("a save swaps in the whole file and leaves nothing behind", () =>
{
    string file = Path.Combine(dir, "safe.json");
    PersonalApps.SafeFile.Write(file, "{ \"a\": 1 }");
    PersonalApps.SafeFile.Write(file, "{ \"a\": 2 }");
    Is("{ \"a\": 2 }", File.ReadAllText(file), "text");
    True(!File.Exists(file + ".tmp"), "no temporary file left");
});
Test("a picture chosen in the icon editor is copied into the data folder and travels with an export", () =>
{
    // On a thread of the kind the shell wants, as Launchpad's shell thread is.
    Exception? failure = null;
    Thread sta = new(() =>
    {
        try
        {
            string data = Path.Combine(dir, "own pictures");
            Icons.Init(data);
            byte[] red = new byte[16 * 16 * 4];
            for (int i = 0; i < red.Length; i += 4) { red[i + 2] = 255; red[i + 3] = 255; }
            string chosen = Path.Combine(dir, "chosen.png");
            Png.Write(chosen, new Icons.Bgra(16, 16, red));
            string? kept = Icons.KeepOwn(chosen);
            True(kept != null && kept.StartsWith("own:") && kept.EndsWith(".png"), $"kept as {kept}");
            Is(kept, Icons.KeepOwn(chosen), "the same picture, the same name");
            File.Delete(chosen);
            string copy = Icons.Resolve(kept!);
            True(File.Exists(copy) && copy.StartsWith(data), "the copy is in the data folder, and stays when the original goes");
            Is(@"D:\old\picture.png", Icons.Resolve(@"D:\old\picture.png"), "an older layout's path is used as it is");
            Dictionary<string, string> exported = Icons.OwnPictures(new[] { kept!, @"D:\old\picture.png" });
            Is(1, exported.Count, "only Launchpad's own pictures are exported");
            File.Delete(copy);
            Icons.TakeOwnPictures(exported);
            True(File.Exists(copy), "an import puts the picture back");
            Icons.TakeOwnPictures(new Dictionary<string, string> { [@"own:..\..\evil.png"] = exported[kept!], ["own:0123456789ABCDEF0123.png"] = Convert.ToBase64String("not a png"u8.ToArray()) });
            True(!File.Exists(Path.Combine(data, "evil.png")) && !File.Exists(Path.Combine(data, "icons", "own", "0123456789ABCDEF0123.png")), "other names and other files are refused");
        }
        catch (Exception e)
        {
            failure = e;
        }
    });
    sta.SetApartmentState(ApartmentState.STA);
    sta.Start();
    sta.Join();
    if (failure != null) throw failure;
});

Console.WriteLine("Repairing layouts");
Test("a damaged or hand-made layout is put right as it loads", () =>
{
    PersonalApps.ThisApp.Logged.Clear();
    LayoutData layout = new()
    {
        Grid = "huge",
        Pages = new() { new() { Id("A"), Id("A"), "junk", "folder:9", Id("B") }, new() { "folder:1" } },
        Folders = new()
        {
            ["folder:1"] = new FolderData { Name = "One", Items = new() { Id("C"), Id("A"), "folder:2" } },
            ["folder:2"] = new FolderData { Name = "Two", Items = new() { Id("D") } },
            ["folder:3"] = new FolderData { Name = "Three", Items = new() { Id("B") } },
        },
        Hidden = new() { Id("B"), Id("E"), @"path:C:\x" },
        Removed = new() { Id("F"), Id("F") },
    };
    Board b = new(new Settings());
    b.Load(layout, Apps(new[] { "A", "B", "C", "D", "E" }));
    Is("standard", b.Layout.Grid, "an unknown grid");
    Is("A B|folder:1 folder:2", string.Join("|", b.Layout.Pages.Select(Show)), "pages: twice, junk and a missing folder gone; a folder on no page at the end");
    Is("C", Show(b.Folder("folder:1")!.Items), "a folder's items: once, and no folder inside");
    Is("D", Show(b.Folder("folder:2")!.Items), "the folder that was inside keeps its own");
    True(b.Folder("folder:3") == null, "a folder left with nothing of its own goes");
    Is("E", Show(b.Layout.Hidden), "hidden: apps only, and not one that is placed");
    Is(1, b.Layout.Removed.Count, "removed: once");
    True(PersonalApps.ThisApp.Logged.Any(l => l.StartsWith("layout repaired:") && l.Contains("items shown more than once")), "said in the log");
});
Test("a sound layout is left exactly as it was, and nothing is logged", () =>
{
    PersonalApps.ThisApp.Logged.Clear();
    Board b = Saved("standard", new[] { new[] { "A", "B" } }, more: l => l.Hidden.Add(Id("C")));
    b.Combine(Id("A"), Id("B"));
    string before = b.Snapshot();
    b.Restore(before);
    Is(before, b.Snapshot(), "unchanged");
    True(!PersonalApps.ThisApp.Logged.Any(l => l.StartsWith("layout repaired")), "nothing logged");
});
Test("Undo and Import go through the same repair, and a newer format is read", () =>
{
    PersonalApps.ThisApp.Logged.Clear();
    Board b = Fresh("A", "B");
    LayoutData odd = new() { Version = 99, Pages = new() { new() { Id("A"), Id("B"), Id("B") } } };
    b.Restore(System.Text.Json.JsonSerializer.Serialize(odd, StoreJson.Default.LayoutData));
    Is("A B", Show(b.Layout.Pages[0]), "repaired");
    Is(Board.LayoutVersion, b.Layout.Version, "now this build's format");
    True(PersonalApps.ThisApp.Logged.Any(l => l.Contains("newer Launchpad")), "the log says it came from a newer Launchpad");
});

Console.WriteLine("Search history and ranking");
Test("Clear history forgets what was opened and what was typed", () =>
{
    Store.Init(Path.Combine(dir, "history test"));
    Usage.Opened(Id("A"), "Rep");
    Store.FlushHistory();
    True(File.ReadAllText(Path.Combine(dir, "history test", "history.json")).Contains("\"rep\""), "kept while not cleared");
    True(Usage.You(Id("A"), "re") > 0.8, "and it counts");
    Usage.Clear();
    Store.FlushHistory();
    Is("[]", File.ReadAllText(Path.Combine(dir, "history test", "history.json")).Trim(), "history.json");
    Is(0.0, Usage.You(Id("A"), "re"), "it no longer counts");
    True(Directory.GetFiles(Path.Combine(dir, "history test")).All(f => !File.ReadAllText(f).Contains("rep")), "nothing typed is left in the data folder");
});
Test("This PC ranking: home folders, documents, recent and opened files come first", () =>
{
    Store.Init(Path.Combine(dir, "ranking test"));
    Settings s = new();
    string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    DateTime old = DateTime.Now.AddYears(-1);
    double Rank(string folder, string name, DateTime when, string typed) => Ranker.Score(new Hit(name, folder, false, when, 0), typed, s).Score;
    True(Rank(docs, "report.docx", old, "report") > Rank(Path.Combine(programs, "App"), "report.docx", old, "report"), "Documents over Program Files");
    True(Rank(docs, "report.docx", old, "report") > Rank(docs, "report.dll", old, "report"), "a document over a library");
    True(Rank(docs, "report.docx", DateTime.Now, "report") > Rank(docs, "report.docx", old, "report"), "today over a year ago");
    True(Rank(docs, "report.docx", old, "report") > Rank(docs, "the old report.docx", old, "report"), "the name's start over its middle");
    Usage.Opened(Path.Combine(docs, "plan.txt"), "plan");
    True(Rank(docs, "plan.txt", old, "plan") > Rank(docs, "plan.md", old, "plan"), "opened through Launchpad before");
    Usage.Clear();
    Store.FlushHistory();
});

Console.WriteLine("Sizes on other screens");
// In units (pixels divided by the scale), as the window has them.
Launchpad.Pad.Metrics M(double w, double h, int cols = 7, int rows = 5, double text = 1) => Launchpad.Pad.Metrics.For(w, h, 1, cols, rows, text);
Test("this laptop (2880 x 1800 at 175%) keeps exactly the sizes it had", () =>
{
    var m = M(1645.7, 1028.6);
    Is(96.0, m.Icon, "icon");
    Is(Launchpad.Pad.TileText.Usual, m.Text, "name and spacing");
    Is(36.0, m.SearchRow, "search row");
    var dense = M(1645.7, 1028.6, 8, 6);
    Is(82.0, dense.Icon, "icon, Dense");
});
Test("a large screen grows its icons and names in step: 4K at 100% about twice this laptop's", () =>
{
    var m = M(3840, 2160);
    True(m.Icon >= 190 && m.Icon <= 205, $"icon {m.Icon}");
    True(m.Text.Size > 27 && m.Text.Size < 30, $"name size {m.Text.Size}");
    True(m.CellH >= m.Icon + m.Text.Gap + 2 * m.Text.Line + 2 * m.Text.Pad, "icon and name fit their cell");
    var qhd = M(2560, 1440);
    True(qhd.Icon > 96 && qhd.Icon < m.Icon, $"1440p at 100%: {qhd.Icon}");
});
Test("small screens are as before: the icon is what fits its cell", () =>
{
    Is(57.0, M(1280, 720).Icon, "1920 x 1080 at 150%");
    Is(65.0, M(1366, 768).Icon, "1366 x 768 at 100%");
    Is(Launchpad.Pad.TileText.Usual, M(1280, 720).Text, "names as usual");
});
Test("Windows' larger text makes the names' line taller and the icons smaller, never cut off", () =>
{
    var usual = M(1645.7, 1028.6);
    foreach (double k in new[] { 1.25, 1.5, 2.25 })
    {
        var m = M(1645.7, 1028.6, text: k);
        True(m.Text.Line >= Math.Ceiling(19 * k), $"{k}: line {m.Text.Line}");
        True(m.Icon <= usual.Icon, $"{k}: icon {m.Icon}");
        True(m.CellH >= m.Icon + m.Text.Gap + 2 * m.Text.Line + 2 * m.Text.Pad, $"{k}: fits its cell");
        True(m.SearchRow >= Math.Round(30 * k) + 6, $"{k}: search row {m.SearchRow}");
    }
});

Console.WriteLine("Matching names");
double Score(string typed, string name, bool file = false, string? folder = null) => Match.Score(typed, NameKey.Of(name, file), folder);
Test("the whole name beats its start, a word, the initials and the middle, in that order", () =>
{
    double whole = Score("code", "code"), start = Score("code", "Codex"), word = Score("code", "Visual Studio Code"), initials = Score("vsc", "Visual Studio Code"), inside = Score("ode", "Visual Studio Code");
    True(whole > start && start > word && word > initials && initials > inside && inside > 0, $"{whole} {start} {word} {initials} {inside}");
});
Test("a shorter name wins among equals", () => True(Score("notes", "Notes app") > Score("notes", "Notes from last year's meeting"), "shorter first"));
Test("Chinese names by pinyin, its initials and a later syllable", () =>
{
    True(Score("weixin", "微信") >= 100, "pinyin");
    True(Score("wx", "微信") >= 50, "initials");
    True(Score("xin", "微信") >= 65, "a later syllable");
    Is(0.0, Score("zz", "微信"), "nothing");
});
Test("a file by its name without the extension; a folder's path counts least", () =>
{
    True(Score("report", "report.docx", file: true) >= 100, "stem");
    Is(10.0, Score("docs", "a.txt", file: true, folder: @"D:\docs"), "path");
    Is(0.0, Score("", "anything"), "nothing typed");
});

Console.WriteLine("Files in the order wanted, from the Listary report (12 Dec 2026)");
// File names from the report's test folders, each list best first as Launchpad should rank them by name alone. Where
// Listary orders them otherwise, the comment says why Launchpad doesn't follow it.
(string Typed, string[] Names)[] wanted =
{
    // A name starting with the text before one where a later word does (Gu: report-draft-final before draft-report);
    // among later words, the earlier one first, as Listary does; inside a word last (Listary: at the bottom).
    ("report", new[] { "report.txt", "report1.txt", "reporting.txt", "reportfinalfinal.txt", "report-draft-final.txt", "draft-report.txt", "WeeklyReportDraft.txt", "weekly-report-draft.txt", "final-draft-report.txt", "myreport.txt" }),
    // The name is rep, whatever its extension (Listary puts "report" first, counting ".txt" as extra length).
    ("rep", new[] { "rep.txt", "repo.txt", "report", "report-draft-final.txt", "draft-report.txt" }),
    ("draft", new[] { "draft-report.txt", "final-draft-report.txt", "WeeklyReportDraft.txt" }),
    // The extension isn't a word of the name (Listary ranks zzzz.abcd with the word starts).
    ("abcd", new[] { "abcd.dat", "abcde", "abcdefgh.dat", "zzAbcdzz.dat", "zz-abcdzz.dat", "zzzz.abcd" }),
    ("qzk", new[] { "qzk", "qzk.dat", "qzkw.dat", "qzkwwwwwwww.dat", "aaQzkbb.dat", "aa_qzkbb.dat" }),
    // Initials and words run together: found, below the name's start and the words.
    ("wrd", new[] { "WeeklyReportDraft.txt", "weekly_report_draft.txt" }),
    ("weeklyreport", new[] { "WeeklyReportDraft.txt", "weekly-report-draft.txt" }),
};
foreach ((string typed, string[] names) in wanted)
    Test($"\"{typed}\": {string.Join(" > ", names)}", () =>
    {
        double[] scores = names.Select(n => Score(typed, n, file: true)).ToArray();
        True(scores.All(s => s > 0), $"all found: {string.Join(", ", scores.Select(s => s.ToString("0.##")))}");
        for (int i = 1; i < names.Length; i++)
            True(scores[i - 1] >= scores[i], $"{names[i - 1]} {scores[i - 1]:0.##} before {names[i]} {scores[i]:0.##}");
    });
Test("the report's rules Launchpad keeps its own way", () =>
{
    // Capitals typed don't matter (Listary finds nothing for "Kilo"); digits start a word (Listary: 2024 inside a word).
    Is(Score("kilo", "kilo.txt", file: true), Score("Kilo", "kilo.txt", file: true), "capitals");
    True(Score("2024", "年度报告2024.pdf", file: true) >= 65, "2024 starts a word");
    True(Score("qzk", "123qzk.dat", file: true) >= 65, "after digits too");
    // A word far in stays above the initials, whatever the name's length.
    True(Score("zz", "aaaa bbbb cccc dddd eeee ffff gggg zz.txt", file: true) > Score("ab", "aaaa bbbb.txt", file: true), "word above initials");
    True(Score("zz", "aaaa bbbb cccc dddd eeee ffff gggg zz.txt", file: true) >= 65, "still a word");
});
Test("This PC asks for letters in order from 3 letters of one word, not for two letters, words or Chinese", () =>
{
    Is("w*r*d*", Ranker.InOrder("wrd"), "wrd");
    Is("w*e*e*k*l*y*r*e*p*o*r*t*", Ranker.InOrder("WeeklyReport"), "lower case");
    Is<string?>(null, Ranker.InOrder("se"), "two letters");
    Is<string?>(null, Ranker.InOrder("report draft"), "two words");
    Is<string?>(null, Ranker.InOrder("报告书"), "Chinese");
    Is<string?>(null, Ranker.InOrder("c++"), "marks");
    Is<string?>(null, Ranker.InOrder("2026"), "digits alone");
    Is("v*8*1*4*", Ranker.InOrder("v814"), "a letter and digits");
});

Console.WriteLine("Finding apps more easily (5 Dec 2026)");
// Apps as this PC's Windows lists them, with what the search goes by: programs, shortcuts' arguments, Store command names.
Board Finder()
{
    List<AppEntry> apps = new()
    {
        new("Microsoft.VisualStudioCode", "Visual Studio Code", @"D:\VS Code\Code.exe") { Args = false },
        new(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\cmd.exe", "Command Prompt", null) { Args = false, File = @"C:\Windows\System32\cmd.exe" },
        new("Microsoft.AutoGenerated.{34D813FC-0172-4FFB-F4DC-4299E9141AAC}", "Developer Command Prompt for VS", @"C:\Windows\System32\cmd.exe") { Args = true },
        new("Microsoft.AutoGenerated.{50A36952-3E6C-752B-7195-60DE50688F88}", "Git CMD", @"D:\Git\git-cmd.exe") { Args = false },
        new("Microsoft.AutoGenerated.{8B2B178D-788B-5D93-2D99-697D551FBBEC}", "Git Bash", @"D:\Git\git-bash.exe") { Args = false },
        new("Microsoft.AutoGenerated.{5E8FC15D-96C5-8C7D-B1AF-2757B67E4C6D}", "Task Manager", @"C:\Windows\System32\taskmgr.exe") { Args = true },
        new("Microsoft.AutoGenerated.{A49227EA-5AF0-D494-A3F1-0918A278ED71}", "PowerShell 7 (x64)", @"C:\Program Files\PowerShell\7\pwsh.exe") { Args = true, ArgsFile = false },
        new(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe", "Windows PowerShell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe") { Args = false },
        new("Microsoft.AutoGenerated.{1CE91AAF-F074-4B04-33D1-602B4632E7EC}", "Developer PowerShell for VS", @"C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe") { Args = true, ArgsFile = true },
        new("MSEdge", "Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe") { Args = true, ArgsFile = false },
        new("Microsoft.AutoGenerated.{5FF50DEF-0A1C-181D-5300-28EB5349486F}", "IDLE (Python 3.13 64-bit)", @"C:\Python\pythonw.exe") { Args = true, ArgsFile = true },
        new("Microsoft.AutoGenerated.{5972EBB8-4AFA-4EED-AEFF-6C692768CE0D}", "Windows Software Development Kit", @"C:\Windows\explorer.exe") { Args = true },
        new("Microsoft.Windows.Explorer", "File Explorer", null) { Args = false },
        new("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Calculator", null),
        new("58272BurakKSE.WinoMailPreview_mhdqskaa8n2sj!CalendarApp", "Wino Calendar", null),
        new("Microsoft.Paint_8wekyb3d8bbwe!App", "Paint", null) { Commands = new[] { "mspaint", "pbrush" } },
        new("Microsoft.ScreenSketch_8wekyb3d8bbwe!App", "Snipping Tool", null) { Commands = new[] { "SnippingTool" } },
        new("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", "Notepad", null) { Commands = new[] { "notepad" } },
        new("Chrome", "Google Chrome", @"C:\Chrome\chrome.exe") { Args = true },
        new("D:\\Weixin\\Weixin.exe", "微信", @"D:\Weixin\Weixin.exe") { Args = false },
        new(@"D:\Node\node.exe", "Node.js", @"D:\Node\node.exe") { Args = false },
        new("Microsoft.Office.EXCEL.EXE.15", "Excel", @"C:\Office\EXCEL.EXE") { Args = false },
        new("Microsoft.Office.POWERPNT.EXE.15", "PowerPoint", @"C:\Office\POWERPNT.EXE") { Args = false },
        new("Microsoft.Office.WINWORD.EXE.15", "Word", @"C:\Office\WINWORD.EXE") { Args = false },
        new(@"D:\图吧工具箱\图吧工具箱2026.exe", "图吧工具箱", @"D:\图吧工具箱\图吧工具箱2026.exe") { Args = false },
    };
    Board b = new(new Settings());
    b.Load(null, apps);
    return b;
}
static string Found(Board b, string typed) => LocalSearch.Find(b, typed, 6).FirstOrDefault()?.Name ?? "(none)";
static double Loose(string typed, string name) => Match.Loose(typed, NameKey.Of(name, false));
Test("letters in order from a word's start, spaces not counted: vscode, gitbash, taskmgr, pinyin too", () =>
{
    Board b = Finder();
    Is("Visual Studio Code", Found(b, "vscode"), "vscode");
    Is("Git Bash", Found(b, "gitbash"), "gitbash");
    True(Match.Score("gitbash", NameKey.Of("Git Bash", false)) >= 80, "a name typed without its spaces is a proper match");
    Is("Task Manager", Found(b, "taskmgr"), "taskmgr");
    Is("图吧工具箱", Found(b, "tubagj"), "full pinyin and initials mixed");
    Is(0.0, Loose("bili", "步骤记录器"), "in pinyin, each new run starts a syllable");
    Is(0.0, Loose("ode", "Visual Studio Code"), "not from the middle of a word");
    Is(0.0, Loose("vs", "Visual Studio Code"), "not under 3 letters");
    True(Loose("vscode", "Visual Studio Code") is > 0 and < Match.Proper, "below every proper match");
});
Test("one slip from 4 letters, two from 8: chorme, exel, powerpiont, calcualtor; not test for best", () =>
{
    Board b = Finder();
    Is("Google Chrome", Found(b, "chorme"), "two letters swapped");
    Is("Excel", Found(b, "exel"), "a letter missing");
    Is("PowerPoint", Found(b, "powerpiont"), "swapped inside the second word");
    Is("Calculator", Found(b, "calcualtor"), "calcualtor");
    Is(0.0, Loose("test", "best"), "the first letter must be right below 6");
    Is(0.0, Loose("abc", "abd"), "not under 4 letters");
});
Test("a loose match never goes above a proper one, however often it was opened", () =>
{
    Store.Init(Path.Combine(dir, "loose test"));
    Board b = Finder();
    for (int i = 0; i < 20; i++) Usage.Opened(Id(@"D:\Node\node.exe"), "node");
    List<Item> found = LocalSearch.Find(b, "note", 6, out int proper);
    Is("Notepad", found[0].Name, "the proper match first");
    True(found.Skip(proper).Any(i => i.Name == "Node.js"), "Node.js after it, as a slip");
    Usage.Clear();
});
Test("a program's name when its shortcut passes none: cmd, winword; not explorer for the SDK", () =>
{
    Board b = Finder();
    List<Item> cmd = LocalSearch.Find(b, "cmd", 6, out int proper);
    Is("Command Prompt", cmd[0].Name, "cmd");
    Is("Git CMD", cmd[1].Name, "then the one with cmd in its name");
    True(cmd.Take(proper).All(i => i.Name != "Developer Command Prompt for VS"), "not the VS prompt, whose shortcut runs cmd.exe with arguments");
    Is("Word", Found(b, "winword"), "winword");
    Is("File Explorer", Found(b, "explorer"), "explorer");
});
Test("a Store app's command and package names: mspaint, snippingtool, windowscalc", () =>
{
    Board b = Finder();
    Is("Paint", Found(b, "mspaint"), "mspaint");
    Is("Snipping Tool", Found(b, "snippingtool"), "snippingtool");
    Is("Calculator", Found(b, "windowscalc"), "the start of its package's name");
});
Test("names in the other language, from Windows or the list, and plain words", () =>
{
    Board b = Finder();
    Is("Calculator", Found(b, "计算器"), "计算器");
    Is("Calculator", Found(b, "jisuanqi"), "its pinyin");
    Is("Calculator", Found(b, "jsq"), "its pinyin's initials");
    Is("Task Manager", Found(b, "任务管理器"), "by the app's id");
    Is("微信", Found(b, "wechat"), "WeChat for 微信, by its program");
    Is("Snipping Tool", Found(b, "screenshot"), "a plain word");
    Is("Snipping Tool", Found(b, "截图"), "the start of 截图工具");
    True(Found(b, "browser") is "Google Chrome" or "Microsoft Edge", "browser");
    Is("Command Prompt", Found(b, "命令提示符"), "a classic tool's name from Windows");
});
Test("an app renamed is still found by Windows' name for it", () =>
{
    Board b = Finder();
    b.SetName(Id("Microsoft.VisualStudioCode"), "Code");
    Is("Code", Found(b, "visual studio"), "visual studio");
});
Test("Settings pages forgive a slip, after every proper match", () =>
{
    Is("bluetooth", FirstPage("bluetoth"), "bluetoth");
    Is("personalization-background", FirstPage("wallpapr"), "a slip in one of its words");
    Launchpad.Search.SettingsPages.Find("bluetooth", 3, out int proper);
    True(proper >= 1, "bluetooth matches properly");
});

Console.WriteLine("Apps before stray files (6 Dec 2026)");
Test("a program's name when it is the app's own: pwsh, msedge, though their shortcuts pass settings", () =>
{
    Board b = Finder();
    List<Item> pwsh = LocalSearch.Find(b, "pwsh", 6, out int proper);
    Is("PowerShell 7 (x64)", pwsh[0].Name, "pwsh");
    True(proper >= 1, "a proper match, not a guess");
    Is("Microsoft Edge", Found(b, "msedge"), "msedge");
    True(LocalSearch.Find(b, "pythonw", 6, out int idle).Take(idle).All(i => i.Name != "IDLE (Python 3.13 64-bit)"), "not pythonw for IDLE, which runs a script");
    True(LocalSearch.Find(b, "cmd", 6, out int cmd).Take(cmd).All(i => i.Name != "Developer Command Prompt for VS"), "still not cmd for the VS prompt");
    True(LocalSearch.Find(b, "powershell", 6, out int ps).Take(ps).Any(i => i.Name == "Windows PowerShell"), "powershell for Windows PowerShell, whose shortcut passes nothing");
});
Test("arguments that name a file, against settings only", () =>
{
    True(!Launchpad.Model.Apps.NamesFile("-WorkingDirectory ~"), "pwsh's");
    True(!Launchpad.Model.Apps.NamesFile("/7"), "Task Manager's");
    True(!Launchpad.Model.Apps.NamesFile("--source-shortcut-location=start-menu"), "Edge's");
    True(Launchpad.Model.Apps.NamesFile(@"/k ""D:\VS\VC\Auxiliary\Build\vcvars64.bat"""), "a VS prompt's");
    True(Launchpad.Model.Apps.NamesFile(@"""D:\Windows Kits\10\"""), "a folder");
    True(Launchpad.Model.Apps.NamesFile("-B helper.pyw"), "a script without a path");
    True(Launchpad.Model.Apps.NamesFile(@"%USERPROFILE%\notes"), "an environment variable");
});
Test("the starts of a name's words count as its initials do: vscode, vstudio; not taskmgr, nor pinyin's", () =>
{
    double vscode = Score("vscode", "Visual Studio Code");
    True(vscode >= 50 && vscode < 65, $"vscode {vscode}");
    True(Score("vstudio", "Visual Studio") >= 50, "vstudio");
    Is(0.0, Score("bizhi", "鼠标指针"), "not bi(ao) zhi in pinyin");
    Is(0.0, Score("taskmgr", "Task Manager"), "letters from inside a word stay a guess");
});
Test("the bar's rows go from the surest down: how the name matched, the Launchpad's items two steps surer and Settings one; rare places, left-out ones last", () =>
{
    static string Rows(List<BarRows.Row> rows) => string.Join(" ", rows.Select(r => r.Source.ToString()[0] + r.Index.ToString()));
    BarRows.Candidate[] found =
    {
        new(BarRows.From.Local, 0, 70, 0), new(BarRows.From.Settings, 0, 70, 0), new(BarRows.From.Pc, 0, 85, 0), new(BarRows.From.Pc, 1, 110, 0),
        new(BarRows.From.Local, 1, 25, 0), new(BarRows.From.Pc, 2, 85, 0, Weak: true), new(BarRows.From.Pc, 3, 110, 0, Clutter: true),
    };
    Is("W0 L0 P1 S0 P0 L1 P2 P3", Rows(BarRows.Order(true, found)), "an app by a word's start with a file named exactly; a guess at an app above rare places");
    // Equally sure: the Launchpad's items, then Settings pages, then This PC; then use, which only orders equals.
    Is("L1 L0 S0 P0", Rows(BarRows.Order(false, new BarRows.Candidate[] { new(BarRows.From.Pc, 0, 82, 5), new(BarRows.From.Settings, 0, 82, 0), new(BarRows.From.Local, 0, 82, 0), new(BarRows.From.Local, 1, 81, 0.3) })), "equals");
    Is(1 + BarRows.Most, BarRows.Order(true, Enumerable.Range(0, 40).Select(i => new BarRows.Candidate(BarRows.From.Pc, i, 80, 0))).Count, "at most 30 results and the web search");
    // Enter: the web search when nothing listed is sure (only rare places), the top result otherwise.
    Is(0, BarRows.Chosen(2, true, top: true, -1, moved: false, sure: false), "nothing sure: the web search");
    Is(1, BarRows.Chosen(2, true, top: true, -1, moved: false, sure: true), "something sure: the top result");
    True(BarRows.Sure(new(BarRows.From.Local, 0, 14, 0)), "a guess at an app's name is sure enough (chorme)");
    True(!BarRows.Sure(new(BarRows.From.Pc, 0, 85, 0, Weak: true)), "a file from a place rarely opened isn't");
});
Test("files no one opens by hand are never in the search bar; programs, the hosts file and Gu's own files are", () =>
{
    string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    True(Places.Never(Path.Combine(windows, @"System32\ntdll.dll"), false) && Places.Never(@"D:\MinGW64\lib\libntdll.a", false), "a .dll, a .a");
    True(Places.Never(@"C:\Users\x\.codex\.tmp\plugins\unity", true), "a tool's temp folder");
    True(Places.Never(@"C:\Users\x\AppData\Local\Google\Chrome\User Data\Default\IndexedDB\https_www.luogu.com.cn_0.indexeddb.leveldb", true), "a browser's storage");
    True(Places.Never(@"D:\Projects\app\node_modules\left-pad\README.md", false), "code's packages");
    True(Places.Never(Path.Combine(windows, @"WinSxS\amd64_notepad\notepad.exe"), false), "Windows' insides");
    True(Places.Never(@"D:\Games\Cache\a.png", false) && !Places.Never(@"D:\Games\Cache", true), "inside a Cache folder, not the folder itself");
    True(Places.Never(@"D:\x\3f2504e0-4f89-11d3-9a0c-0305e82c3301.txt", false), "a name a machine made");
    True(!Places.Never(Path.Combine(Places.Own[0], "3f2504e0-4f89-11d3-9a0c-0305e82c3301.txt"), false), "not in Gu's own folders");
    True(!Places.Never(Path.Combine(windows, @"System32\drivers\etc\hosts"), false), "the hosts file");
    True(!Places.Never(Path.Combine(windows, @"System32\cmd.exe"), false), "System32's programs");
    True(!Places.Never(@"C:\Program Files\App\app.exe", false), "Program Files is held back, not hidden");
    True(!Places.Never(Path.Combine(Places.Own[0], "report.docx"), false), "a document");
    Hit hit = new("ntdll.dll", Path.Combine(windows, "System32"), false, DateTime.Now, 0);
    Is(0, Ranker.ForBar(new List<Ranked> { new(hit, 110, 0.5, 0, 0, 0, Never: true) }).Count, "not even opened once, with nothing else found");
});
Test("a This PC row is weak when rare or matched only inside a word, and never opened", () =>
{
    Hit hit = new("pwsh", @"C:\Users\x\AppData\Roaming\App", true, DateTime.Now.AddYears(-1), 0);
    True(new Ranked(hit, 110, 0, 0, -0.5, 0.2, true).Weak, "in AppData");
    True(!new Ranked(hit, 110, 0.3, 0, -0.5, 0.2, true).Weak, "unless opened");
    True(new Ranked(hit, 35, 0, 0, 0, 0, false).Weak, "only inside a word");
    True(!new Ranked(hit, 65, 0, 0, 0, 0, false).Weak, "a word's start is strong");
});
Test("a guess opened after typing it is a proper match from then on", () =>
{
    Store.Init(Path.Combine(dir, "picked test"));
    Board b = Finder();
    LocalSearch.Find(b, "exel", 6, out int before);
    Is(0, before, "a guess at first");
    Usage.Opened(Id("Microsoft.Office.EXCEL.EXE.15"), "exel");
    List<Item> after = LocalSearch.Find(b, "exel", 6, out int proper);
    Is("Excel", after[0].Name, "Excel");
    Is(1, proper, "proper now, File Explorer still a guess");
    Usage.Clear();
});

Console.WriteLine("Files Gu would never open (6 Dec 2026)");
string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
Test("clutter: programs' folders anywhere, tools' dot folders, Store apps, machine files and names, other accounts, caches", () =>
{
    Places.SetApps(new[]
    {
        new AppEntry("Steam", "Steam", @"D:\Steam\Steam.exe"),
        new AppEntry("Tool", "Tool", Path.Combine(home, "Desktop", "tool.exe")),
        new AppEntry("Handoff", "Handoff", @"D:\Projects\Handoff\app\Handoff.exe"),
    });
    True(Places.Clutter(@"D:\Steam\steamapps\common\game\icon.png", false), "an app's folder on D:");
    True(!Places.Clutter(@"D:\Steamy\notes.txt", false), "not a folder that only starts the same");
    True(!Places.Clutter(Path.Combine(home, "Desktop", "essay.docx"), false), "a program kept on the Desktop doesn't make the Desktop a program's folder");
    True(!Places.Clutter(@"D:\Projects\Handoff\README.md", false), "only the program's own folder, not the project around it");
    True(Places.Clutter(@"C:\Program Files\App\readme.txt", false), "Program Files");
    True(Places.Clutter(Path.Combine(home, ".claude", "skills", "notes.md"), false), "a tool's dot folder in the user folder");
    True(Places.Clutter(@"D:\WindowsApps\Some.App_1.0_x64__abc\logo.png", false), "Store apps on D:");
    True(Places.Clutter(@"D:\Docs\strings.mui", false), "a machine file");
    True(Places.Clutter(@"D:\WeChat_Files\msg\attach\080c706650fe30edb6f7ec4ea510666c", true), "a name a machine made");
    True(Places.Clutter(@"D:\x\{8E3EF5A2-585E-453B-B16C-B46E05A62DAC}.txt", false), "a GUID");
    True(!Places.Clutter(@"D:\Pictures\Screenshot 2026-12-05 125618.png", false), "a screenshot's date isn't a machine's name");
    True(Places.Clutter(Path.Combine(Path.GetDirectoryName(home)!, "SomeoneElse", "Desktop", "x.txt"), false), "another account's folder");
    True(!Places.Clutter(Path.Combine(Path.GetDirectoryName(home)!, "Public", "Documents", "x.txt"), false), "but not Public");
    True(Places.Clutter(@"D:\App\Cache\notes.txt", false), "a cache folder");
    True(!Places.Clutter(@"D:\Notes\cachet.txt", false), "not a name that only contains cache");
    True(!Places.Clutter(@"D:\School\HW 25.10.20 syn.pdf", false), "homework");
});
Test("always kept: in Gu's own or put-first folders, or opened", () =>
{
    Places.SetApps(new[] { new AppEntry("Steam", "Steam", @"D:\Steam\Steam.exe") });
    Settings settings = new() { Boost = new() { @"D:\Steam\screenshots" } };
    Hit inDownloads = new("notes.txt", Path.Combine(Launchpad.Search.Ranker.DownloadsFolder, "Cache"), false, DateTime.Now.AddYears(-1), 0);
    True(!Ranker.Score(inDownloads, "notes", settings).Clutter, "in Downloads, even in a folder named Cache");
    True(!Ranker.Score(new Hit("shot.png", @"D:\Steam\screenshots", false, DateTime.Now.AddYears(-1), 0), "shot", settings).Clutter, "in a put-first folder");
    True(Ranker.Score(new Hit("shot.png", @"D:\Steam\logs", false, DateTime.Now.AddYears(-1), 0), "shot", settings).Clutter, "in Steam's own folder");
    True(!Ranker.Score(new Hit("shot.png", @"D:\Steam\logs", false, DateTime.Now.AddYears(-1), 3), "shot", settings).Clutter, "unless Everything counted it opened");
});
Test("the first rows leave clutter out and keep Show more; nothing but clutter is shown only when nothing else is found", () =>
{
    static Ranked Row(int n, bool clutter) => new(new Hit($"f{n}", @"D:\x", false, DateTime.Now, 0), 100 - n, 0, 0, 0, 0, false, clutter);
    List<Ranked> mixed = Enumerable.Range(0, 30).Select(n => Row(n, n % 3 == 0)).ToList();
    List<Ranked> first = Ranker.FirstOf(mixed, _ => true, () => false);
    Is(Ranker.FirstRows + 1, first.Count, "fifteen rows and one more");
    True(first.All(r => !r.Clutter), "no clutter among them");
    List<Ranked> few = Ranker.FirstOf(Enumerable.Range(0, 6).Select(n => Row(n, n % 2 == 0)).ToList(), _ => true, () => false);
    Is("False False False True", string.Join(" ", few.Select(r => r.Clutter)), "three rows, then one clutter row for Show more");
    Is(3, Ranker.FirstShown(few), "only the three are shown first");
    Is(3, Ranker.ForBar(few).Count, "nor does the bar show it");
    List<Ranked> only = Ranker.FirstOf(Enumerable.Range(0, 4).Select(n => Row(n, true)).ToList(), _ => true, () => false);
    Is(4, only.Count, "nothing but clutter");
    Is(4, Ranker.FirstShown(only), "is shown");
    Is(4, Ranker.ForBar(only).Count, "in the bar too");
    Is(0, Ranker.FirstShown(only, othersFound: true), "but not when the Launchpad found something: pwsh finds PowerShell 7, not its files");
    Is(0, Ranker.ForBar(only, othersFound: true).Count, "nor in the bar");
});

Console.WriteLine("Edge cases (4 Dec 2026)");
static List<string> AllPlaced(Board b) => b.AllPlacedIds().Where(x => !x.StartsWith("folder:")).ToList();
Test("an item dropped on itself makes no folder and changes nothing", () =>
{
    Board b = Fresh(Names("A", 10));
    string before = b.Snapshot();
    string? made = null;
    try
    {
        made = b.Combine(Id("A03"), Id("A03"));
    }
    catch (Exception e)
    {
        throw new Exception($"threw {e.GetType().Name}");
    }
    Is(null, made, "folder");
    Is(before, b.Snapshot(), "layout");
});
Test("an item dropped on the two-item folder it is in stays on the Launchpad", () =>
{
    Board b = Fresh(Names("A", 10));
    string folder = b.Combine(Id("A01"), Id("A02"))!;
    b.Combine(folder, Id("A02"));
    Is(10, AllPlaced(b).Distinct().Count(), "items placed");
});
Test("an app Windows lists twice is placed once", () =>
{
    Board first = Fresh("A", "B", "A");
    Is("A B", Show(first.Layout.Pages[0]), "first start");
    Board later = Fresh("A", "B");
    later.Merge(Apps(new[] { "A", "B", "C", "C" }));
    Is("A B C", Show(later.Layout.Pages[0]), "a later read");
});
Test("a read that finds no apps at all (the shell failed) fades nothing", () =>
{
    Board b = Fresh(Names("A", 10));
    b.Merge(new List<AppEntry>());
    Is(0, b.Items.Values.Count(i => i.Missing), "faded");
    Is(10, AllPlaced(b).Count, "placed");
});
Test("a folder taken apart on a full page keeps every item, in order", () =>
{
    Board b = Fresh(Names("A", 40));
    List<string> order = AllPlaced(b);
    string folder = b.Combine(Id("A00"), Id("A01"))!;
    for (int i = 2; i < 12; i++) b.Combine(folder, Id($"A{i:00}"));
    b.Dissolve(folder);
    Is(string.Join(" ", order), string.Join(" ", AllPlaced(b)), "order");
    True(b.Layout.Pages.All(p => p.Count <= b.Capacity), "no page over full: " + Counts(b));
});
Test("hiding one app of a two-app folder: the folder gives way; shown again, it goes to the end", () =>
{
    Board b = Fresh(Names("A", 10));
    string folder = b.Combine(Id("A01"), Id("A02"))!;
    b.Hide(Id("A02"));
    True(b.Folder(folder) == null, "the folder is gone");
    Is(Id("A01"), b.Layout.Pages[0][1], "A01 in the folder's place");
    Is(1, b.HiddenCount, "hidden");
    b.Unhide(Id("A02"));
    Is(Id("A02"), b.Layout.Pages[^1][^1], "at the end");
    Is(0, b.HiddenCount, "none hidden");
});
Test("a hidden app removed leaves the hidden list and doesn't come back", () =>
{
    Board b = Fresh(Names("A", 5));
    b.Hide(Id("A02"));
    b.Remove(Id("A02"));
    Is(0, b.HiddenCount, "hidden");
    b.Merge(Apps(Names("A", 5)));
    True(!AllPlaced(b).Contains(Id("A02")) && !b.Layout.Hidden.Contains(Id("A02")), "stays out");
});
Test("Reset brings removed and hidden apps back, A to Z, with no folders", () =>
{
    Store.Init(Path.Combine(dir, "reset test"));
    Board b = Fresh(Names("A", 8));
    b.Remove(Id("A03"));
    b.Hide(Id("A04"));
    b.Combine(Id("A00"), Id("A01"));
    Store.SaveLayout(b.Layout);
    b.Reset(Apps(Names("A", 8)));
    Is(string.Join(" ", Names("A", 8)), Show(b.Layout.Pages[0]), "pages");
    True(b.Layout.Folders.Count == 0 && b.Layout.Hidden.Count == 0 && b.Layout.Removed.Count == 0, "no folders, hidden or removed");
    True(Store.Backups().Count >= 1, "the layout before was backed up");
});
Test("Reset changes only the places: added files and folders, names, icon changes and a PC folder's left pane and orders stay", () =>
{
    Store.Init(Path.Combine(dir, "reset keeps"));
    Board b = Fresh(Names("A", 8));
    string file = Path.Combine(dir, "reset keeps.txt");
    File.WriteAllText(file, "x");
    string added = b.Add(file);
    b.SetName(Id("A05"), "Fifth");
    b.SetLook(Id("A06"), new IconLook { Scale = 1.2 });
    b.Layout.Sidebar = new() { @"D:\Projects" };
    b.Layout.Sorts[@"d:\projects"] = "date-";
    b.Layout.Groups[@"d:\projects"] = "type";
    b.Combine(Id("A00"), Id("A01"));
    b.Reset(Apps(Names("A", 8)));
    // A to Z by the names shown: A05 is "Fifth" now.
    Is("A00 A01 A02 A03 A04 A06 A07 A05 " + added, Show(b.Layout.Pages[0]), "the apps A to Z, then the added file");
    Is("Fifth", b.Get(Id("A05"))?.Name ?? "(none)", "a name changed stays");
    True(b.Look(Id("A06"))?.Scale == 1.2, "an icon change stays");
    True(b.Layout.Sidebar?.Single() == @"D:\Projects" && b.Layout.Sorts[@"d:\projects"] == "date-" && b.Layout.Groups[@"d:\projects"] == "type", "the left pane and the folder's order and groups stay");
    True(b.Get(added) is { Kind: ItemKind.File }, "the file's item is there");
    True(b.Layout.Folders.Count == 0, "no folders");
});
Test("a file removed and added again is there once", () =>
{
    Board b = Fresh("A");
    string file = Path.Combine(dir, "again.txt");
    File.WriteAllText(file, "x");
    string id = b.Add(file);
    b.Remove(id);
    b.Add(file);
    Is(1, AllPlaced(b).Count(x => x == id), "placed");
});
Test("a file that goes fades, and comes back when it is there again", () =>
{
    Board b = Fresh("A");
    string file = Path.Combine(dir, "comes and goes.txt");
    File.WriteAllText(file, "x");
    string id = b.Add(file);
    File.Delete(file);
    b.RefreshPaths(Board.PathFacts(b.AddedPaths()));
    True(b.Get(id)!.Missing, "faded");
    File.WriteAllText(file, "x");
    List<Item> back = b.RefreshPaths(Board.PathFacts(b.AddedPaths()));
    True(!b.Get(id)!.Missing && back.Count == 1, "back");
});
Test("a file or folder on a network share is placed at start without the disk being asked, its kind from its name; RefreshPaths puts it right", () =>
{
    True(!Board.QuickToLookAt(@"\\nowhere-4f1c\share\report.pdf") && Board.QuickToLookAt(@"C:\Windows"), "a share is asked off the window thread, this PC's C: at once");
    string report = @"\\nowhere-4f1c\share\report.pdf", projects = @"\\nowhere-4f1c\share\Projects";
    LayoutData layout = new() { Pages = new() { new() { Id("A"), "path:" + report, "path:" + projects } } };
    Board b = new(new Settings());
    long started = System.Diagnostics.Stopwatch.GetTimestamp();
    b.Load(layout, Apps(new[] { "A" }));
    double ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    True(ms < 500, $"loaded in {ms:0} ms");
    True(b.Guessed, "said, so the apps' read looks soon");
    Is(ItemKind.File, b.Get("path:" + report)!.Kind, "report.pdf: a file");
    Is(ItemKind.Dir, b.Get("path:" + projects)!.Kind, "Projects: a folder");
    True(!b.Get("path:" + report)!.Missing, "not faded until looked at");
    b.RefreshPaths(new Dictionary<string, bool?>(StringComparer.OrdinalIgnoreCase) { [report] = null, [projects] = false });
    True(b.Get("path:" + report)!.Missing, "gone: faded");
    Is(ItemKind.File, b.Get("path:" + projects)!.Kind, "Projects was a file after all");
    string here = Path.Combine(dir, "here.txt");
    File.WriteAllText(here, "x");
    Board local = new(new Settings());
    local.Load(new LayoutData { Pages = new() { new() { "path:" + here, "path:" + Path.Combine(dir, "not there.txt") } } }, Apps(new[] { "A" }));
    True(!local.Guessed && local.Get("path:" + Path.Combine(dir, "not there.txt"))!.Missing, "on this PC's own drive the disk is asked at once");
});
Test("grids switched smaller and larger keep every item, in order", () =>
{
    Board b = Fresh(Names("A", 100));
    string order = string.Join(" ", AllPlaced(b));
    foreach (string grid in new[] { "roomy", "dense", "standard", "dense", "roomy", "standard" })
    {
        b.SetGrid(grid);
        Is(order, string.Join(" ", AllPlaced(b)), grid);
        True(b.Layout.Pages.All(p => p.Count is > 0 && p.Count <= b.Capacity), $"{grid}: pages {Counts(b)}");
    }
});
Test("the last item removed leaves one empty page", () =>
{
    Board b = Fresh("A");
    b.Remove(Id("A"));
    Is(1, b.Layout.Pages.Count, "pages");
    Is(0, b.Layout.Pages[0].Count, "items");
});
Test("a new folder made on a full page loses nothing and lands next to that page", () =>
{
    Board b = Fresh(Names("A", 40));
    string folder = b.NewFolder(0);
    (int page, _) = b.Find(folder);
    True(page is 0 or 1, $"on page {page}");
    Is(40, AllPlaced(b).Count, "items");
});
Test("an app on a page and in a folder at once (a hand-made layout) is shown once", () =>
{
    LayoutData layout = new() { Pages = new() { new() { Id("A"), "folder:1", Id("B") } }, Folders = new() { ["folder:1"] = new FolderData { Name = "F", Items = new() { Id("B"), Id("C") } } } };
    Board b = new(new Settings());
    b.Load(layout, Apps(new[] { "A", "B", "C" }));
    Is(3, AllPlaced(b).Count, "placed: " + string.Join(" ", AllPlaced(b)));
});
Test("names with no letters, or empty, can be matched without errors", () =>
{
    foreach (string name in new[] { "", " ", "+++", "...", "7-Zip", "C++ Builder", "😀 Fun" })
    {
        NameKey key = NameKey.Of(name, false);
        Match.Score("+", key);
        Match.Score("7", key);
    }
    True(Score("c++", "C++ Builder") >= 80, "c++");
    True(Score("7z", "7-Zip") > 0, "7z");
});
Test("typed text is matched whatever its case and the spaces around it", () =>
{
    Is(Score("notes", "Notes"), Score("  NOTES ", "Notes"), "case and spaces");
    True(Score("wei xin", "微信") >= 65, "pinyin in two words");
    True(Score("微", "微信") >= 80, "a Chinese start");
});
Test("an icon look at its usual values isn't kept", () =>
{
    Board b = Fresh("A");
    b.SetLook(Id("A"), new IconLook());
    True(!b.Layout.Custom.ContainsKey(Id("A")), "nothing kept");
    b.SetLook(Id("A"), new IconLook { Scale = 1.2 });
    True(b.Layout.Custom.ContainsKey(Id("A")), "a change is kept");
    b.SetLook(Id("A"), null);
    True(!b.Layout.Custom.ContainsKey(Id("A")), "Reset forgets it");
});
Test("a damaged settings file is read as the usual settings, and says it wasn't read", () =>
{
    string folder = Path.Combine(dir, "settings test");
    Store.Init(folder);
    Store.LoadSettings(out bool read);
    True(!read, "missing: not read");
    Store.SaveSettings(new Settings { Icons = "plain", FirstRunDone = true });
    Settings good = Store.LoadSettings(out read);
    True(read && good.Icons == "plain", "read");
    File.WriteAllText(Path.Combine(folder, "settings.json"), "{ \"icons\": ");
    PersonalApps.ThisApp.Logged.Clear();
    Settings s = Store.LoadSettings(out read);
    True(!read && s.Icons == "plate" && !s.FirstRunDone, "damaged: the usual ones, not read");
    True(PersonalApps.ThisApp.Logged.Any(l => l.Contains("settings.json")), "logged");
});
Test("a read listing under half the apps fades none and asks for another; a fuller one fades the missing", () =>
{
    Board b = Fresh(Names("A", 10));
    b.Merge(Apps(Names("A", 4)));
    True(b.ShortRead, "short");
    Is(0, b.Items.Values.Count(i => i.Missing), "faded after a short read");
    b.Merge(Apps(Names("A", 8)));
    True(!b.ShortRead, "not short");
    Is("A08 A09", string.Join(" ", b.Items.Values.Where(i => i.Missing).Select(i => i.Id[4..]).OrderBy(x => x)), "faded after a fuller read");
    b.Merge(Apps(Names("A", 10)));
    Is(0, b.Items.Values.Count(i => i.Missing), "all back");
});
Test("after an Import, installed apps the file didn't name join the end without a dot", () =>
{
    Board b = Fresh(Names("A", 6));
    Board other = Fresh("A00", "A01", "Other");
    b.Restore(other.Snapshot());
    b.Merge(Apps(Names("A", 6)), markNew: false);
    Is(6, AllPlaced(b).Count(id => id != Id("Other")), "every installed app placed");
    Is(0, b.Layout.New.Count, "dots");
});
Test("This PC's commands in the taskbar icon's menu: Open, the network drives, Properties, Manage last; each a program and an icon this PC has", () =>
{
    List<Launchpad.Model.Setup.PcCommand> commands = Launchpad.Model.Setup.PcCommands(key => key);
    Is("open map disconnect properties manage", string.Join(" ", commands.Select(c => c.Key)), "commands");
    Is("Open MapNetworkDrive DisconnectNetworkDrive Properties Manage", string.Join(" ", commands.Select(c => c.Title)), "names");
    True(commands.All(c => File.Exists(c.File) && File.Exists(c.Icon)), "programs and icons on this PC");
});
Test("Run as admin: classic apps, and the Store apps Windows offers it for (Terminal), not the others (Calculator)", () =>
{
    static Item App(AppEntry entry) => new() { Id = "app:" + entry.Parsing, Name = entry.Name, Kind = ItemKind.App, App = entry };
    True(App(new AppEntry("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "Terminal", null) { Admin = true }).CanRunAsAdmin, "Terminal");
    True(!App(new AppEntry("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Calculator", null) { Admin = false }).CanRunAsAdmin, "not Calculator");
    True(!App(new AppEntry("Some.App_x!App", "Unread", null)).CanRunAsAdmin, "not a Store app not read yet");
    True(App(new AppEntry(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\cmd.exe", "Command Prompt", null)).CanRunAsAdmin, "a classic app");
});
Test("uninstallers are left out, but not a program called Uninstall Tool, nor helpers", () =>
{
    AppEntry App(string name, string? target) => new(target ?? ("Auto." + name), name, target);
    List<AppEntry> listed = new()
    {
        App("Uninstall Tool", @"D:\Uninstall Tool\UninstallTool.exe"),
        App("Node.js", @"C:\Program Files\nodejs\node.exe"),
        App("Uninstall Node.js", null),
        App("腾讯会议", @"D:\TencentMeeting\WeMeet\wemeetapp.exe"),
        App("卸载 腾讯会议", null),
        App("卸载", null),
        App("Uninstall Foo", null),
    };
    Is("Uninstall Tool|Node.js|腾讯会议|Uninstall Foo", string.Join("|", Launchpad.Model.Apps.LeaveOutUninstallers(listed).Select(a => a.Name)), "left");
    True(Launchpad.Model.Apps.IsUninstallerFile(@"D:\WeMeet\WeMeetUninstall.exe") && Launchpad.Model.Apps.IsUninstallerFile(@"C:\x\unins000.exe") && Launchpad.Model.Apps.IsUninstallerFile(@"D:\YoudaoDict\uninst.exe") && Launchpad.Model.Apps.IsUninstallerFile(@"C:\x\Uninstall.exe"), "uninstaller files");
    True(!Launchpad.Model.Apps.IsUninstallerFile(@"D:\Uninstall Tool\UninstallTool.exe") && !Launchpad.Model.Apps.IsUninstallerFile(@"C:\x\uninstall.txt"), "not uninstallers");
    True(Launchpad.Model.Apps.Wanted("Uninstall Tool", @"D:\Uninstall Tool\UninstallTool.exe", @"D:\Uninstall Tool\UninstallTool.exe"), "Uninstall Tool wanted");
    True(!Launchpad.Model.Apps.Wanted("卸载网易有道翻译", @"D:\YoudaoDict\uninst.exe", @"D:\YoudaoDict\uninst.exe"), "an uninstaller by its file");
    True(Launchpad.Model.Apps.Wanted("WeChat Helper", @"C:\WeChat\helper.exe", @"C:\WeChat\helper.exe"), "a Helper is an app");
    True(!Launchpad.Model.Apps.Wanted("WinRAR help", @"C:\WinRAR\WinRAR.exe", @"C:\WinRAR\WinRAR.exe"), "help is left out");
    True(!Launchpad.Model.Apps.Wanted("Python 3.13 Manuals (64-bit)", @"C:\Python\Doc\index.exe", @"C:\Python\Doc\index.exe"), "a manual is left out");
    True(Launchpad.Model.Apps.Wanted("获取帮助", "Microsoft.GetHelp_8wekyb3d8bbwe!App", null), "a Store app whatever its name");
});

Console.WriteLine("Glass");
static byte[] Screen(params (byte Grey, int Count)[] parts) => parts.SelectMany(p => Enumerable.Repeat(new[] { p.Grey, p.Grey, p.Grey, (byte)0 }, p.Count).SelectMany(x => x)).ToArray();
static double WhiteOn(double grey, double dim)
{
    double c = grey * (1 - dim) / 255, l = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    return 1.05 / (l + 0.05);
}
Test("over dark windows the glass isn't darkened at all", () =>
{
    Is(0.0, Launchpad.Pad.GlassDim.For(Screen((30, 900), (90, 100))), "dark");
    Is(0.0, Launchpad.Pad.GlassDim.For(Screen((20, 970), (255, 30))), "a little white, under 5%");
});
Test("over a white window, just dark enough for white names at 4.5:1", () =>
{
    double dim = Launchpad.Pad.GlassDim.For(Screen((255, 1000)));
    True(dim > 0.45 && dim < 0.6, $"strength {dim:0.00}");
    double contrast = WhiteOn(255, dim);
    True(contrast >= 4.5 && contrast < 4.8, $"contrast {contrast:0.00}");
    double mixed = Launchpad.Pad.GlassDim.For(Screen((30, 800), (240, 200)));
    True(WhiteOn(240, mixed) >= 4.5, "the brightest part decides");
    // Read before the blur fades in: the Acrylic's own darkening is allowed for, not added to.
    double read = Launchpad.Pad.GlassDim.For(Screen((255, 1000)), Launchpad.Pad.GlassDim.AcrylicKeeps);
    double shown = 255 * Launchpad.Pad.GlassDim.AcrylicKeeps;
    True(WhiteOn(shown, read) >= 4.5 && WhiteOn(shown, read) < 4.8, $"white over the glass at {WhiteOn(shown, read):0.00}:1");
});

Console.WriteLine("Left Alt or Ctrl twice");
// Left Alt (or Ctrl) tapped twice opens the search bar: keys as (key, down, time in ms).
const int Click = -1;
static bool TapsOf(Launchpad.Pad.DoubleTap taps, params (int Vk, bool Down, uint At)[] keys)
{
    bool fired = false;
    foreach ((int vk, bool down, uint at) in keys)
    {
        // Click: a mouse button going down or the wheel, which RawTaps hands on as Other.
        if (vk == Click)
        {
            taps.Other();
            fired = false;
        }
        else fired = taps.Key(vk, down, at);
    }
    return fired;
}
static bool Taps(params (int Vk, bool Down, uint At)[] keys) => TapsOf(Launchpad.Pad.DoubleTap.ForLeftAlt(), keys);
static bool CtrlTaps(params (int Vk, bool Down, uint At)[] keys) => TapsOf(Launchpad.Pad.DoubleTap.ForCtrl(), keys);
const int LAlt = 0xA4, RAlt = 0xA5, Tab = 0x09, Shift = 0xA0, KeyA = 0x41, LCtrl = 0xA2, RCtrl = 0xA3, KeyC = 0x43;
Test("Left Alt tapped twice opens the search bar, and only on the second key-up", () =>
{
    True(Taps((LAlt, true, 1000), (LAlt, false, 1080), (LAlt, true, 1250), (LAlt, false, 1330)), "a quick double tap");
    True(!Taps((LAlt, true, 1000), (LAlt, false, 1080), (LAlt, true, 1250)), "not before the second goes up");
    // Held, Windows repeats the key-down: still one tap.
    True(Taps((LAlt, true, 1000), (LAlt, true, 1030), (LAlt, true, 1060), (LAlt, false, 1100), (LAlt, true, 1200), (LAlt, false, 1260)), "repeats while held");
    // The time Windows stamps wraps around after 49 days.
    True(Taps((LAlt, true, uint.MaxValue - 100), (LAlt, false, uint.MaxValue - 20), (LAlt, true, 100), (LAlt, false, 180)), "across the wrap");
});
Test("Alt+Tab, Alt+Shift, Right Alt, a held Alt and slow taps don't open it", () =>
{
    True(!Taps((LAlt, true, 1000), (Tab, true, 1050), (Tab, false, 1100), (LAlt, false, 1150), (LAlt, true, 1250), (LAlt, false, 1300)), "Alt+Tab, then a tap");
    True(!Taps((LAlt, true, 1000), (LAlt, false, 1080), (LAlt, true, 1200), (Shift, true, 1220), (Shift, false, 1260), (LAlt, false, 1300)), "Alt+Shift switches the keyboard");
    True(!Taps((LAlt, true, 1000), (LAlt, false, 1080), (KeyA, true, 1100), (KeyA, false, 1150), (LAlt, true, 1200), (LAlt, false, 1280)), "a letter between the taps");
    True(!Taps((RAlt, true, 1000), (RAlt, false, 1080), (RAlt, true, 1200), (RAlt, false, 1280)), "Right Alt");
    True(!Taps((RAlt, true, 1000), (RAlt, false, 1080), (LAlt, true, 1200), (LAlt, false, 1280)), "one of each");
    True(!Taps((LAlt, true, 1000), (LAlt, false, 1600), (LAlt, true, 1700), (LAlt, false, 1780)), "the first held 0.6 s");
    True(!Taps((LAlt, true, 1000), (LAlt, false, 1080), (LAlt, true, 1700), (LAlt, false, 1780)), "0.6 s apart");
    True(!Taps((LAlt, false, 1000), (LAlt, true, 1100), (LAlt, false, 1180)), "a key-up whose down came before the watch, then one tap");
});
Test("three taps open it once; four open it twice (open, then close)", () =>
{
    Launchpad.Pad.DoubleTap taps = Launchpad.Pad.DoubleTap.ForLeftAlt();
    int fired = 0;
    uint at = 1000;
    for (int i = 0; i < 4; i++)
    {
        taps.Key(LAlt, true, at);
        if (taps.Key(LAlt, false, at + 60)) fired++;
        at += 200;
        if (i == 2) Is(1, fired, "after three");
    }
    Is(2, fired, "after four");
});

Test("Ctrl tapped twice, either Ctrl, opens it too; Ctrl+C, Ctrl+Shift and Alt don't", () =>
{
    True(CtrlTaps((LCtrl, true, 1000), (LCtrl, false, 1070), (LCtrl, true, 1220), (LCtrl, false, 1290)), "Left Ctrl twice");
    True(CtrlTaps((RCtrl, true, 1000), (RCtrl, false, 1070), (RCtrl, true, 1220), (RCtrl, false, 1290)), "Right Ctrl twice");
    True(!CtrlTaps((LCtrl, true, 1000), (KeyC, true, 1030), (KeyC, false, 1060), (LCtrl, false, 1080), (LCtrl, true, 1200), (LCtrl, false, 1260)), "Ctrl+C, then a tap");
    True(!CtrlTaps((LCtrl, true, 1000), (LCtrl, false, 1070), (LCtrl, true, 1200), (Shift, true, 1220), (Shift, false, 1250), (LCtrl, false, 1290)), "Ctrl+Shift");
    True(!CtrlTaps((LAlt, true, 1000), (LAlt, false, 1070), (LAlt, true, 1200), (LAlt, false, 1260)), "Left Alt twice is not Ctrl twice");
    True(!Taps((LCtrl, true, 1000), (LCtrl, false, 1070), (LCtrl, true, 1200), (LCtrl, false, 1260)), "and Ctrl twice is not Left Alt twice");
    Is(LCtrl, Launchpad.Pad.DoubleTap.FromRaw(0x11, false), "raw input's Ctrl");
    Is(RCtrl, Launchpad.Pad.DoubleTap.FromRaw(0x11, true), "raw input's right Ctrl");
    Is(RAlt, Launchpad.Pad.DoubleTap.FromRaw(0x12, true), "raw input's right Alt");
});

Test("Ctrl or Alt held for a click or the wheel isn't a tap: Ctrl+click twice picks two files", () =>
{
    True(!CtrlTaps((LCtrl, true, 1000), (Click, true, 1040), (LCtrl, false, 1080), (LCtrl, true, 1200), (Click, true, 1240), (LCtrl, false, 1280)), "Ctrl+click, Ctrl+click");
    True(!CtrlTaps((LCtrl, true, 1000), (Click, true, 1040), (LCtrl, false, 1080), (LCtrl, true, 1200), (LCtrl, false, 1280)), "Ctrl+click, then a tap");
    True(!CtrlTaps((LCtrl, true, 1000), (LCtrl, false, 1080), (Click, true, 1120), (LCtrl, true, 1200), (LCtrl, false, 1280)), "a click between two taps");
    True(!Taps((LAlt, true, 1000), (Click, true, 1040), (LAlt, false, 1080), (LAlt, true, 1200), (Click, true, 1240), (LAlt, false, 1280)), "Alt+click twice (two cursors in an editor)");
    True(CtrlTaps((LCtrl, true, 1000), (LCtrl, false, 1080), (LCtrl, true, 1200), (LCtrl, false, 1280)), "Ctrl twice still opens it");
    True(CtrlTaps((LCtrl, true, 1000), (Click, true, 1040), (LCtrl, false, 1080), (LCtrl, true, 1200), (LCtrl, false, 1280), (LCtrl, true, 1400), (LCtrl, false, 1480)), "and does after a Ctrl+click");
});
Test("the mouse is watched only while a double tap may be on its way", () =>
{
    Launchpad.Pad.DoubleTap taps = Launchpad.Pad.DoubleTap.ForCtrl();
    True(!taps.Waiting(1000), "not before Ctrl");
    taps.Key(LCtrl, true, 1000);
    True(taps.Waiting(1100), "while Ctrl is down");
    True(!taps.Waiting(1500), "not once it is held too long for a tap");
    taps.Key(LCtrl, false, 1080);
    True(taps.Waiting(1300), "between the taps");
    True(!taps.Waiting(1500), "not once the second is too late");
    taps.Key(KeyC, true, 1200);
    True(!taps.Waiting(1210), "not after another key");
    taps.Key(KeyC, false, 1250);
    taps.Key(LCtrl, true, 1400);
    taps.Key(LCtrl, false, 1450);
    taps.Key(LCtrl, true, 1550);
    True(taps.Key(LCtrl, false, 1600) && !taps.Waiting(1600), "not after a double tap");
});

Console.WriteLine("Windows Settings pages in the search bar");
static string FirstPage(string typed) => Launchpad.Search.SettingsPages.Find(typed, 3).FirstOrDefault()?.Uri ?? "(none)";
Test("Settings pages by English name, Chinese name, pinyin and more words", () =>
{
    Is("bluetooth", FirstPage("bluetooth"), "bluetooth");
    Is("bluetooth", FirstPage("蓝牙"), "蓝牙");
    Is("bluetooth", FirstPage("lanya"), "lanya");
    Is("bluetooth", FirstPage("lan'ya"), "lan'ya, as the input method writes it while composing");
    Is("sound", FirstPage("sound"), "sound");
    Is("sound", FirstPage("声音"), "声音");
    Is("sound", FirstPage("shengyin"), "shengyin");
    Is("personalization-background", FirstPage("wallpaper"), "wallpaper");
    Is("personalization-background", FirstPage("bizhi"), "bizhi");
    Is("colors", FirstPage("dark mode"), "dark mode");
    Is("colors", FirstPage("深色"), "深色");
    Is("network-wifi", FirstPage("wifi"), "wifi");
    Is("display", FirstPage("fenbianlv"), "fenbianlv");
    Is("display", FirstPage("屏幕"), "屏幕");
    Is("windowsupdate", FirstPage("windows update"), "windows update");
    Is("appsfeatures", FirstPage("uninstall"), "uninstall");
    Is("recovery", FirstPage("chongzhi"), "chongzhi (重置)");
});
Test("the search bar's web search: Google, with what was typed kept whole (spaces, Chinese, & = # ?)", () =>
{
    Is("https://www.google.com/search?q=note", Launchpad.Model.Apps.SearchUrl("note"), "a word");
    Is("https://www.google.com/search?q=%E8%93%9D%E7%89%99%20%E8%AE%BE%E7%BD%AE", Launchpad.Model.Apps.SearchUrl("蓝牙 设置"), "Chinese and a space");
    Is("https://www.google.com/search?q=a%26b%3Dc%23d%3Fe%2Bf", Launchpad.Model.Apps.SearchUrl("a&b=c#d?e+f"), "signs that would end the search early");
});
Test("Enter on the web search waits for This PC when nothing else is listed yet, so a file on its way opens instead of Google", () =>
{
    // Typed, nothing of the Launchpad's: only the web search while This PC is on its way, chosen.
    BarRows.Candidate file = new(BarRows.From.Pc, 0, 85, 0), app = new(BarRows.From.Local, 0, 85, 0);
    var rows = BarRows.Order(true, Array.Empty<BarRows.Candidate>());
    Is(1, rows.Count, "rows while This PC is on its way");
    int chosen = BarRows.Chosen(rows.Count, true, top: true, -1, moved: false);
    Is(0, chosen, "the web search, the one row, is chosen");
    True(BarRows.EnterWaits(rows[chosen].Source == BarRows.From.Web, moved: false, pcComing: true), "Enter waits for This PC");
    // This PC answers with a file: the file is chosen, and the waiting Enter opens it.
    rows = BarRows.Order(true, new[] { file });
    chosen = BarRows.Chosen(rows.Count, true, top: false, chosen, moved: false);
    Is(BarRows.From.Pc, rows[chosen].Source, "the file that came is chosen");
    // This PC answers with nothing: the web search stays chosen, and Enter searches.
    rows = BarRows.Order(true, Array.Empty<BarRows.Candidate>());
    Is(0, BarRows.Chosen(rows.Count, true, top: false, 0, moved: false), "still the web search");
    True(!BarRows.EnterWaits(true, moved: false, pcComing: false), "This PC answered: Enter searches");
    // Up or a click chose it: Enter searches at once, and This PC's rows coming don't take the choice away.
    True(!BarRows.EnterWaits(true, moved: true, pcComing: true), "chosen by hand: no wait");
    rows = BarRows.Order(true, new[] { file });
    Is(0, BarRows.Chosen(rows.Count, true, top: false, 0, moved: true), "chosen by hand stays");
    // Something of the Launchpad's is listed: it is chosen, not the web search.
    rows = BarRows.Order(true, new[] { app });
    Is(BarRows.From.Local, rows[BarRows.Chosen(rows.Count, true, top: true, -1, moved: false)].Source, "the app is chosen");
});
Test("Store apps' command names: a folder that can't be read loses only its own app's names", () =>
{
    string apps = Path.Combine(dir, "windowsapps");
    foreach (string family in new[] { "A.First_x", "C.Third_x" })
    {
        Directory.CreateDirectory(Path.Combine(apps, family));
        File.WriteAllText(Path.Combine(apps, family, family[0] + "cmd.exe"), "");
    }
    // B, between them: a link to a folder that isn't there, which can't be listed.
    using (System.Diagnostics.Process link = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(apps, "B.Second_x")}\" \"{Path.Combine(dir, "gone")}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
        link.WaitForExit();
    try
    {
        True(Directory.Exists(Path.Combine(apps, "B.Second_x")), "the broken link was made");
        var found = Launchpad.Model.Apps.StoreCommands(apps);
        Is("A.First_x C.Third_x", string.Join(" ", found.Keys.Order()), "families read");
        Is("Ccmd", string.Join(" ", found["C.Third_x"]), "the one after the broken link");
    }
    finally
    {
        // The link alone, not followed: the folder's removal at the end can't go through it.
        if (Directory.Exists(Path.Combine(apps, "B.Second_x"))) Directory.Delete(Path.Combine(apps, "B.Second_x"));
    }
});
Test("no Settings pages for one letter or for nonsense", () =>
{
    Is("(none)", FirstPage("s"), "one letter");
    Is("(none)", FirstPage("xyzzy"), "xyzzy");
    Is("(none)", FirstPage("qq"), "qq");
});
Test("every Chinese name and word of the Settings list has its pinyin, so the dictionary is never loaded for them", () =>
{
    var pages = (Launchpad.Search.SettingsPages.Page[])typeof(Launchpad.Search.SettingsPages).GetField("List", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    var pinyin = (Dictionary<string, string>)typeof(Launchpad.Search.SettingsPages).GetField("Pinyin", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    List<string> missing = new();
    foreach (var p in pages)
    {
        if (p.Zh.Any(NameKey.IsChinese) && !pinyin.ContainsKey(p.Zh)) missing.Add(p.Zh);
        foreach (string w in p.Words.Split(' ', StringSplitOptions.RemoveEmptyEntries)) if (w.Any(NameKey.IsChinese) && !pinyin.ContainsKey(w)) missing.Add(w);
    }
    Is(0, missing.Count, "missing: " + string.Join(", ", missing));
    Is(pages.Length, pages.Select(p => p.Uri).Distinct().Count(), "each address once");
});

Console.WriteLine("Folders from the PC, as Explorer's Details list");
Test("a PC folder's items: hidden and system ones left out, folders first, names as Explorer orders them (2 before 10)", () =>
{
    string f = Path.Combine(dir, "pc folder");
    Directory.CreateDirectory(Path.Combine(f, "Sub"));
    foreach (string n in new[] { "file10.txt", "file2.txt", "b.pdf", "hidden.txt", "system.txt" }) File.WriteAllText(Path.Combine(f, n), "x");
    File.SetAttributes(Path.Combine(f, "hidden.txt"), FileAttributes.Hidden);
    File.SetAttributes(Path.Combine(f, "system.txt"), FileAttributes.Hidden | FileAttributes.System);
    List<PcEntry> read = PcFolder.Read(f);
    Is(4, read.Count, "items");
    string Order(PcSort by, bool down) => string.Join(" ", PcFolder.Rows(read, by, down, _ => "", groups: false, DateTime.Now).Select(r => r.Entry!.Name));
    Is("Sub b.pdf file2.txt file10.txt", Order(PcSort.Name, false), "by name");
    Is("Sub file10.txt file2.txt b.pdf", Order(PcSort.Name, true), "by name the other way, the folder still first");
    File.SetLastWriteTime(Path.Combine(f, "file2.txt"), DateTime.Now.AddDays(-3));
    File.SetLastWriteTime(Path.Combine(f, "b.pdf"), DateTime.Now.AddDays(-2));
    File.SetLastWriteTime(Path.Combine(f, "file10.txt"), DateTime.Now.AddDays(-1));
    read = PcFolder.Read(f);
    Is("Sub file10.txt b.pdf file2.txt", Order(PcSort.Date, true), "newest first");
    Is("Sub file10.txt", string.Join(" ", PcFolder.Read(f, most: 2).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal)), "at most two: the newest");
    Is("", PcFolder.SizeText(read.First(e => e.IsFolder)), "a folder has no size");
    string size = PcFolder.SizeText(read.First(e => e.Name == "b.pdf"));
    True(size.StartsWith('1') && size.EndsWith("KB"), $"a 1-byte file is 1 KB, as Explorer writes it ({size})");
    True(PcFolder.When(new DateTime(2026, 12, 10, 0, 7, 0)).Contains("2026"), "a date in Windows' own format");
    True(PcFolder.Logical("file2", "file10") < 0, "file2 before file10");
});
Test("as Explorer: a system item that isn't hidden shows (C:\\Windows\\Fonts); hidden ones with Hidden items on; Windows' own (hidden and system) never", () =>
{
    string f = Path.Combine(dir, "pc folder attributes");
    Directory.CreateDirectory(Path.Combine(f, "Fonts"));
    foreach (string n in new[] { "plain.txt", "system.txt", "hidden.txt", "protected.txt" }) File.WriteAllText(Path.Combine(f, n), "x");
    File.SetAttributes(Path.Combine(f, "Fonts"), FileAttributes.Directory | FileAttributes.System | FileAttributes.ReadOnly);
    File.SetAttributes(Path.Combine(f, "system.txt"), FileAttributes.System);
    File.SetAttributes(Path.Combine(f, "hidden.txt"), FileAttributes.Hidden);
    File.SetAttributes(Path.Combine(f, "protected.txt"), FileAttributes.Hidden | FileAttributes.System);
    string Names(bool hidden) => string.Join(" ", PcFolder.Read(f, hidden: hidden).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
    Is("Fonts plain.txt system.txt", Names(false), "hidden items off");
    Is("Fonts hidden.txt plain.txt system.txt", Names(true), "hidden items on");
    True(PcFolder.Read(f, hidden: true).Single(e => e.Name == "hidden.txt").Hidden, "a hidden one is marked, to show faded");
    // Put back, so the folder can go at the end.
    File.SetAttributes(Path.Combine(f, "Fonts"), FileAttributes.Directory);
});
Test("a folder of 1,000 files is read and ordered in under 100 ms", () =>
{
    string f = Path.Combine(dir, "pc folder of 1000");
    Directory.CreateDirectory(f);
    for (int i = 0; i < 1000; i++) File.WriteAllText(Path.Combine(f, $"item {i}.txt"), "");
    PcFolder.Read(f);
    long started = System.Diagnostics.Stopwatch.GetTimestamp();
    List<PcRowData> rows = PcFolder.Rows(PcFolder.Read(f), PcSort.Name, false, _ => "", groups: false, DateTime.Now);
    double ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    Is(1000, rows.Count, "rows");
    Is("item 999.txt", rows[^1].Entry!.Name, "999 last, as Explorer orders numbers");
    True(ms < 100, $"read and ordered in {ms:0} ms");
});
Test("grouped as Explorer's Group by: by size (Tiny, Small…), by name (A – H…), by type; the largest first when sorted down", () =>
{
    DateTime now = new(2026, 12, 10, 12, 0, 0);
    List<PcEntry> items = new()
    {
        new("big.iso", @"C:\x\big.iso", false, now, 2L << 30),
        new("note.txt", @"C:\x\note.txt", false, now, 2000),
        new("Album", @"C:\x\Album", true, now, 0),
        new("song.mp3", @"C:\x\song.mp3", false, now, 5L << 20),
        new("empty.txt", @"C:\x\empty.txt", false, now, 0),
        new("报告.docx", @"C:\x\报告.docx", false, now, 30000),
    };
    string Show(PcGroup g, bool down = false) => string.Join(" ", PcFolder.Rows(items, PcSort.Name, down, e => System.IO.Path.GetExtension(e.Name), g, now).Select(r => r.Group != null ? $"[{r.Group}]" : r.Entry!.Name));
    Is("[FolderColumn] Album [SizeEmpty] empty.txt [SizeTiny] note.txt [SizeSmall] 报告.docx [SizeMedium] song.mp3 [SizeHuge] big.iso", Show(PcGroup.Size), "by size");
    Is("[SizeHuge] big.iso [SizeMedium] song.mp3 [SizeSmall] 报告.docx [SizeTiny] note.txt [SizeEmpty] empty.txt [FolderColumn] Album", Show(PcGroup.Size, down: true), "by size, the largest first");
    Is("[=A – H] Album big.iso empty.txt [=I – P] note.txt [=Q – Z] song.mp3 [NameOther] 报告.docx", Show(PcGroup.Name), "by name");
    Is("[=] Album [=.docx] 报告.docx [=.iso] big.iso [=.mp3] song.mp3 [=.txt] empty.txt note.txt", Show(PcGroup.Type), "by type");
});
Test("names as Explorer shows them: a shortcut never with .lnk, a known kind without its extension when Explorer hides them", () =>
{
    PcEntry E(string name, bool folder = false) => new(name, @"C:\x\" + name, folder, DateTime.Now, 1);
    Func<string, bool> known = ext => ext is ".pdf" or ".txt";
    Is("Tool", PcFolder.Shown(E("Tool.lnk"), false, known), "a shortcut, extensions shown");
    Is("report.pdf", PcFolder.Shown(E("report.pdf"), false, known), "extensions shown");
    Is("report", PcFolder.Shown(E("report.pdf"), true, known), "known, extensions hidden");
    Is("data.zzz", PcFolder.Shown(E("data.zzz"), true, known), "unknown kind keeps it");
    Is(".gitignore", PcFolder.Shown(E(".gitignore"), true, _ => true), "all extension");
    Is("Photos.2026", PcFolder.Shown(E("Photos.2026", folder: true), true, _ => true), "a folder");
    True(PcFolder.Known(".txt") && !PcFolder.Known(".zz7q"), "Windows knows .txt, not .zz7q");
});
Test("a PC folder that is gone says so; Downloads opens newest first, others by name", () =>
{
    bool gone = false;
    try { PcFolder.Read(Path.Combine(dir, "no such folder 4f1c")); }
    catch (DirectoryNotFoundException) { gone = true; }
    True(gone, "gone");
    Is("(Date, True)", PcFolder.Usual(Launchpad.Search.Ranker.DownloadsFolder).ToString(), "Downloads");
    Is("(Name, False)", PcFolder.Usual(dir).ToString(), "another folder");
});
Test("Downloads' date groups, as Explorer's: Today, Yesterday, Earlier this week, Last week and on", () =>
{
    DateTime thursday = new(2026, 12, 10, 0, 30, 0), sunday = new(2026, 12, 20, 12, 0, 0);
    string G(DateTime t, DateTime now) => PcFolder.Group(t, now, DayOfWeek.Monday);
    Is("Today", G(new(2026, 12, 10, 0, 7, 0), thursday), "today");
    Is("Yesterday", G(new(2026, 12, 9, 18, 36, 0), thursday), "yesterday");
    Is("EarlierThisWeek", G(new(2026, 12, 7, 1, 0, 0), thursday), "Monday");
    Is("LastWeek", G(new(2026, 12, 6, 23, 0, 0), thursday), "the Sunday before");
    Is("LastWeek", G(new(2026, 11, 30, 8, 0, 0), thursday), "last week's Monday, in November");
    Is("LastMonth", G(new(2026, 11, 29, 8, 0, 0), thursday), "November");
    Is("EarlierThisMonth", G(new(2026, 12, 3, 8, 0, 0), sunday), "earlier in December");
    Is("EarlierThisYear", G(new(2026, 3, 14, 20, 5, 0), thursday), "March");
    Is("LongAgo", G(new(2025, 7, 2, 16, 40, 0), thursday), "last year");
    Is("Today", G(new(2026, 12, 11, 9, 0, 0), thursday), "a date to come counts as today");
    List<PcEntry> items = new()
    {
        new("music.mp3", @"C:\x\music.mp3", false, new(2025, 7, 2, 16, 40, 0), 5),
        new("holiday.jpg", @"C:\x\holiday.jpg", false, new(2026, 12, 10, 0, 2, 0), 5),
        new("tool.exe", @"C:\x\tool.exe", false, new(2026, 12, 9, 18, 36, 0), 5),
        new("Projects", @"C:\x\Projects", true, new(2026, 12, 10, 0, 1, 0), 0),
        new("report.pdf", @"C:\x\report.pdf", false, new(2026, 12, 10, 0, 7, 0), 5),
    };
    string shown = string.Join(" ", PcFolder.Rows(items, PcSort.Date, true, _ => "", groups: true, thursday).Select(r => r.Group != null ? $"[{r.Group}]" : r.Entry!.Name));
    Is("[Today] Projects report.pdf holiday.jpg [Yesterday] tool.exe [LongAgo] music.mp3", shown, "rows");
    shown = string.Join(" ", PcFolder.Rows(items, PcSort.Name, false, _ => "", groups: true, thursday).Select(r => r.Group != null ? $"[{r.Group}]" : r.Entry!.Name));
    Is("Projects holiday.jpg music.mp3 report.pdf tool.exe", shown, "by name: no groups");
});

Console.WriteLine("Explorer's functions in PC folders: Windows' own copying, moving, deleting, the clipboard, undo");
Test("copy, move and rename, each undone and done again; several renamed as Explorer numbers them", () =>
{
    string f = Path.Combine(dir, "ops"), sub = Path.Combine(f, "Sub");
    Directory.CreateDirectory(sub);
    string a = Path.Combine(f, "a.txt"), b = Path.Combine(f, "b.txt");
    File.WriteAllText(a, "a");
    File.WriteAllText(b, "b");
    List<string>? copied = FileOps.Copy(0, new[] { a }, f);
    Is("a - Copy.txt", string.Join(" ", copied!.Select(Path.GetFileName)), "a copy in its own folder, named as Explorer names it");
    List<(string From, string To)>? moved = FileOps.Move(0, new[] { b }, sub);
    True(moved!.Count == 1 && File.Exists(Path.Combine(sub, "b.txt")) && !File.Exists(b), "moved into the subfolder");
    True(FileOps.Journal.Undo(0) && File.Exists(b) && !File.Exists(Path.Combine(sub, "b.txt")), "undo: moved back");
    True(FileOps.Journal.Redo(0) && File.Exists(Path.Combine(sub, "b.txt")), "redo: moved again");
    True(FileOps.Rename(0, a, "first.txt") && File.Exists(Path.Combine(f, "first.txt")), "renamed");
    True(FileOps.Journal.Undo(0) && File.Exists(a), "undo: the old name");
    string c = Path.Combine(f, "c.md");
    File.WriteAllText(c, "c");
    List<(string From, string To)> all = FileOps.RenameAll(0, new[] { a, c }, "Holiday.txt");
    Is("Holiday.txt Holiday (2).md", string.Join(" ", all.Select(x => Path.GetFileName(x.To))), "several: the first takes the name, the others are counted, each keeps its extension");
    Is(Path.Combine(f, "Holiday (2).txt"), FileOps.Unique(f, "Holiday.txt", false), "the next free name (Holiday (2).md is another name)");
    True(FileOps.IsInside(sub, f) && !FileOps.IsInside(f, sub), "a folder never goes into itself");
});
Test("deleted to the Recycle Bin and put back from it, as Restore does", () =>
{
    string f = Path.Combine(dir, "ops bin");
    Directory.CreateDirectory(Path.Combine(f, "inner"));
    string file = Path.Combine(f, "gone 5c1e.txt"), folder = Path.Combine(f, "inner");
    File.WriteAllText(file, "kept");
    File.WriteAllText(Path.Combine(folder, "x.txt"), "x");
    True(FileOps.Delete(0, new[] { file, folder }, forGood: false) && !File.Exists(file) && !Directory.Exists(folder), "both in the Recycle Bin");
    True(FileOps.Journal.Undo(0) && File.ReadAllText(file) == "kept" && File.Exists(Path.Combine(folder, "x.txt")), "undo: both back, the folder with what it held");
    True(FileOps.Journal.Redo(0) && !File.Exists(file), "redo: deleted again");
    True(FileOps.Journal.Undo(0) && File.ReadAllText(file) == "kept", "undo once more: back again (it stayed in the Recycle Bin)");
    // The Deleted toast's Undo names its deletion: after Undo and Redo of it, the toast still finds it.
    True(FileOps.Delete(0, new[] { file }, forGood: false, out FileOps.Change? noted) && noted != null && !File.Exists(file), "deleted, noted for the toast");
    True(FileOps.Journal.Undo(0) && FileOps.Journal.Redo(0) && !File.Exists(file), "undone and redone");
    True(FileOps.Journal.Undo(0, noted) && File.ReadAllText(file) == "kept", "the toast's Undo puts it back");
    True(FileOps.Delete(0, new[] { file }, forGood: true, ask: false) && !File.Exists(file), "deleted for good, not in the Recycle Bin");
    True(!FileOps.Restore(file, DateTime.Now.AddMinutes(-1)), "so it can't be put back");
});
Test("several folders renamed keep a dot typed in the name; a moved item's place is found after Windows renamed it", () =>
{
    string f = Path.Combine(dir, "ops names");
    string one = Path.Combine(f, "Old.Project"), two = Path.Combine(f, "Other"), note = Path.Combine(f, "note.txt");
    Directory.CreateDirectory(one);
    Directory.CreateDirectory(two);
    File.WriteAllText(note, "n");
    Is("Vol.2026 Vol.2026 (2)", string.Join(" ", FileOps.RenameAll(0, new[] { one, two }, "Vol.2026").Select(x => Path.GetFileName(x.To))), "folders: the whole name");
    Is("Notes Notes (2) Notes (3).txt", string.Join(" ", FileOps.RenameAll(0, new[] { Path.Combine(f, "Vol.2026"), Path.Combine(f, "Vol.2026 (2)"), note }, "Notes").Select(x => Path.GetFileName(x.To))), "a folder first, then a file keeping its extension");
    // Moved into a folder that had a.txt and Sub already: kept both (a (2).txt), a folder merged, b.txt as it was, c.txt replaced.
    HashSet<string> Set(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);
    string[] gone = { @"C:\from\a.txt", @"C:\from\Sub", @"C:\from\b.txt", @"C:\from\c.txt" };
    List<(string From, string To)> landed = FileOps.Landed(gone, @"C:\to", Set("a.txt", "Sub", "c.txt", "x.txt"), Set("a.txt", "a (2).txt", "Sub", "b.txt", "c.txt", "x.txt"), p => p.EndsWith("Sub"), out List<(string, string)> undoable);
    Is(@"Sub>Sub a.txt>a (2).txt b.txt>b.txt c.txt>c.txt", string.Join(" ", landed.OrderBy(l => l.From, StringComparer.Ordinal).Select(l => $"{Path.GetFileName(l.From)}>{Path.GetFileName(l.To)}")), "where each landed");
    Is("a.txt b.txt c.txt", string.Join(" ", undoable.Select(u => Path.GetFileName(u.Item1)).OrderBy(n => n, StringComparer.Ordinal)), "undo moves back all but the merged folder");
});
Test("undoing a move Windows renamed (\"keep both\") brings the item back under its own name; redo and undo again", () =>
{
    string f = Path.Combine(dir, "ops keep both"), from = Path.Combine(f, "from"), to = Path.Combine(f, "to");
    Directory.CreateDirectory(from);
    Directory.CreateDirectory(to);
    foreach ((string name, string renamed, bool folder) in new[] { ("a.txt", "a (2).txt", false), ("Pics", "Pics (2)", true) })
    {
        string mine = Path.Combine(from, name), landed = Path.Combine(to, renamed);
        if (folder) Directory.CreateDirectory(Path.Combine(mine, "in")); else File.WriteAllText(mine, "mine");
        if (folder) Directory.CreateDirectory(Path.Combine(to, name)); else File.WriteAllText(Path.Combine(to, name), "there");
        // What Windows does when the name is taken and "keep both" is chosen, noted as FileOps.Move notes it (see Landed).
        if (folder) Directory.Move(mine, landed); else File.Move(mine, landed);
        FileOps.Journal.Add(new FileOps.Change("move", null, new() { (mine, landed) }));
        True(FileOps.Journal.Undo(0) && Path.Exists(mine) && !Path.Exists(landed), $"{name}: undo: back as {name}");
        True(FileOps.Journal.Redo(0) && Path.Exists(landed) && !Path.Exists(mine), $"{name}: redo: {renamed} again");
        True(FileOps.Journal.Undo(0) && Path.Exists(mine) && (!folder || Directory.Exists(Path.Combine(mine, "in"))), $"{name}: undo again: back, with what it held");
    }
});
static string Renamed(List<(string From, string To)> done) => string.Join(" ", done.Select(x => $"{Path.GetFileName(x.From)}>{Path.GetFileName(x.To)}"));
Test("several renamed: a name another of them has is free once it moves, one something else has is passed over, two swapping names go by a passing name; each undone", () =>
{
    string f = Path.Combine(dir, "ops rename many"), g = Path.Combine(dir, "ops rename taken"), s = Path.Combine(dir, "ops rename swap");
    foreach (string d in new[] { f, g, s }) Directory.CreateDirectory(d);
    string F(string n) => Path.Combine(f, n);
    File.WriteAllText(F("y.txt"), "y");
    File.WriteAllText(F("x.txt"), "x");
    Is("x.txt>x (2).txt y.txt>x.txt", Renamed(FileOps.RenameAll(0, new[] { F("y.txt"), F("x.txt") }, "x")), "y.txt and x.txt renamed x: both renamed");
    True(File.ReadAllText(F("x.txt")) == "y" && File.ReadAllText(F("x (2).txt")) == "x", "each where it should be");
    True(FileOps.Journal.Undo(0) && File.ReadAllText(F("y.txt")) == "y" && File.ReadAllText(F("x.txt")) == "x" && !File.Exists(F("x (2).txt")), "undo: both back");
    True(FileOps.Journal.Redo(0) && File.ReadAllText(F("x.txt")) == "y" && File.ReadAllText(F("x (2).txt")) == "x", "redo");
    string G(string n) => Path.Combine(g, n);
    foreach ((string n, string text) in new[] { ("a.txt", "a"), ("b.txt", "b"), ("n (2).txt", "other") }) File.WriteAllText(G(n), text);
    Is("a.txt>n.txt b.txt>n (3).txt", Renamed(FileOps.RenameAll(0, new[] { G("a.txt"), G("b.txt") }, "n")), "a name something else has is passed over");
    Is("other", File.ReadAllText(G("n (2).txt")), "and that file is left as it was");
    string S(string n) => Path.Combine(s, n);
    File.WriteAllText(S("k (2).txt"), "first");
    File.WriteAllText(S("k.txt"), "second");
    FileOps.RenameAll(0, new[] { S("k (2).txt"), S("k.txt") }, "k");
    True(File.ReadAllText(S("k.txt")) == "first" && File.ReadAllText(S("k (2).txt")) == "second" && Directory.GetFiles(s).Length == 2, "swapped, no passing name left");
    True(FileOps.Journal.Undo(0) && File.ReadAllText(S("k (2).txt")) == "first" && File.ReadAllText(S("k.txt")) == "second" && Directory.GetFiles(s).Length == 2, "undo: swapped back");
});
Test("a copy counts only what it made, so Undo leaves a file written there meanwhile; items from the folder itself and from another are copied together", () =>
{
    HashSet<string> Set(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);
    List<string> made = FileOps.CopiesMade(new[] { @"C:\a\report.pdf", @"C:\a\Pics" }, Set("report.pdf", "Pics"),
        Set("report.pdf", "Pics", "report - Copy.pdf", "report - 副本 (2).pdf", "Pics - Copy", "download.zip", "reportcard.pdf"), p => p.EndsWith("Pics"));
    Is("Pics - Copy report - Copy.pdf report - 副本 (2).pdf", string.Join(" ", made.OrderBy(n => n, StringComparer.Ordinal)), "Windows' names for the copies, not a download or another name");
    Is("note.txt", string.Join(" ", FileOps.CopiesMade(new[] { @"C:\b\note.txt" }, Set(), Set("note.txt", "other.txt"), _ => false)), "from another folder: its own name");
    string f = Path.Combine(dir, "ops copy mixed"), o = Path.Combine(dir, "ops copy other");
    Directory.CreateDirectory(f);
    Directory.CreateDirectory(o);
    File.WriteAllText(Path.Combine(f, "a.txt"), "a");
    File.WriteAllText(Path.Combine(o, "b.txt"), "b");
    List<string>? copied = FileOps.Copy(0, new[] { Path.Combine(f, "a.txt"), Path.Combine(o, "b.txt") }, f);
    Is("a - Copy.txt b.txt", string.Join(" ", (copied ?? new()).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)), "one from here and one from elsewhere, in one paste");
    True(FileOps.Journal.Undo(0) && !File.Exists(Path.Combine(f, "a - Copy.txt")) && !File.Exists(Path.Combine(f, "b.txt")) && File.Exists(Path.Combine(f, "a.txt")), "undo: both copies go, the original stays");
});
Test("a deletion's own Undo puts back its files though something was renamed since", () =>
{
    string f = Path.Combine(dir, "ops delete then rename");
    Directory.CreateDirectory(f);
    string gone = Path.Combine(f, "gone 7d2a.txt"), other = Path.Combine(f, "other.txt");
    File.WriteAllText(gone, "kept");
    File.WriteAllText(other, "o");
    True(FileOps.Delete(0, new[] { gone }, forGood: false, out FileOps.Change? deleted) && deleted != null && !File.Exists(gone), "deleted to the Recycle Bin");
    True(FileOps.Rename(0, other, "renamed.txt"), "something renamed since");
    True(FileOps.Journal.Undo(0, deleted) && File.ReadAllText(gone) == "kept", "the deletion's Undo: back");
    True(File.Exists(Path.Combine(f, "renamed.txt")), "the rename stays");
    True(!FileOps.Journal.Undo(0, deleted), "not undone twice");
});
Test("the keys in a PC folder's list pass over group lines; Home and Page Up stop at the first item", () =>
{
    PcEntry E(string n) => new(n, @"C:\x\" + n, false, default, 1);
    List<PcRowData> rows = new() { new("Today", null), new(null, E("a")), new(null, E("b")), new("Yesterday", null), new(null, E("c")), new(null, E("d")) };
    Is(1, PcFolder.Step(rows, 5, -rows.Count), "Home from the last item");
    Is(1, PcFolder.Step(rows, -1, -rows.Count), "Home with nothing chosen yet");
    Is(5, PcFolder.Step(rows, -1, rows.Count), "End with nothing chosen yet");
    Is(1, PcFolder.Step(rows, 4, -4), "Page Up near the top");
    Is(1, PcFolder.Step(rows, 1, -1), "Up on the first item stays");
    Is(4, PcFolder.Step(rows, 2, 1), "Down passes over Yesterday's line");
    Is(2, PcFolder.Step(rows, 4, -1), "Up passes over it too");
    Is(1, PcFolder.Step(rows, -1, 1), "Down with nothing chosen: the first item");
    Is(-1, PcFolder.Step(new List<PcRowData> { new("Today", null) }, -1, 1), "no items");
});
Test("New: Windows' own kinds, a folder first; compressed to ZIP and extracted; a shortcut beside its item", () =>
{
    string f = Path.Combine(dir, "ops new");
    Directory.CreateDirectory(f);
    List<FileOps.NewKind> kinds = FileOps.NewKinds();
    // Which kinds depends on the programs installed (and a test's shell may see a copy of the registry): a folder first,
    // and a text document always, even where Windows' own entry for it is missing (as on this PC, 12 Dec 2026).
    FileOps.NewKind file = kinds.First(k => k.Extension == ".txt");
    True(kinds[0].IsFolder && kinds.Count(k => k.Extension == ".txt") == 1, $"{kinds.Count} kinds: a folder first, one text document among them: {string.Join(" ", kinds.Skip(1).Select(k => k.Extension))}");
    string folder = FileOps.Create(f, kinds[0], "New folder");
    string text = FileOps.Create(f, file, "New Text Document");
    string again = FileOps.Create(f, kinds[0], "New folder");
    Is($"New folder|New Text Document{file.Extension}|New folder (2)", string.Join("|", new[] { folder, text, again }.Select(Path.GetFileName)), "names");
    File.WriteAllText(Path.Combine(folder, "in.txt"), "inside");
    string zip = FileOps.Compress(new[] { folder, text }, f);
    Is("New folder.zip", Path.GetFileName(zip), "the ZIP takes the first item's name");
    string back = FileOps.Extract(zip);
    True(File.ReadAllText(Path.Combine(back, "New folder", "in.txt")) == "inside" && File.Exists(Path.Combine(back, Path.GetFileName(text))), "extracted into a folder of its name, as it was");
    string link = FileOps.Shortcut(text);
    Is("New Text Document - Shortcut.lnk", Path.GetFileName(link), "a shortcut named as Explorer names it");
    True(FileOps.Journal.Undo(0) && !File.Exists(link), "undo: the shortcut goes (to the Recycle Bin)");
    True(FileOps.Journal.Redo(0) && File.Exists(link), "redo: back from it");
    string elsewhere = Path.Combine(f, "elsewhere");
    Directory.CreateDirectory(elsewhere);
    string there = FileOps.Shortcut(text, elsewhere);
    True(Path.GetDirectoryName(there) == elsewhere && File.Exists(there), "a shortcut in another folder (the Desktop, where the item's own can't be written to)");
});
Test("a ZIP that can't be finished (a file in use) is taken away again, as is a damaged ZIP's folder", () =>
{
    string f = Path.Combine(dir, "ops zip fails");
    Directory.CreateDirectory(f);
    string locked = Path.Combine(f, "locked.txt");
    File.WriteAllText(locked, "in use");
    using (FileStream hold = new(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        bool threw = false;
        try
        {
            FileOps.Compress(new[] { locked }, f);
        }
        catch (IOException)
        {
            threw = true;
        }
        True(threw, "the error is still said (as a toast in the Launchpad)");
    }
    True(!File.Exists(Path.Combine(f, "locked.zip")), "no half-made ZIP left");
    string bad = Path.Combine(f, "damaged.zip");
    File.WriteAllText(bad, "not a zip");
    bool failed = false;
    try
    {
        FileOps.Extract(bad);
    }
    catch (InvalidDataException)
    {
        failed = true;
    }
    True(failed && !Directory.Exists(Path.Combine(f, "damaged")), "no folder left from a damaged ZIP");
});
// Only text can be put back afterwards: a picture or files on the clipboard would be lost, so the test waits for another time.
if (ClipHoldsMore()) Console.WriteLine("  skip  files on the clipboard: it holds more than text now (a picture, files), which this test would lose");
else Test("files on the clipboard as Explorer puts them, cut or copied; pasted into a folder (the text that was there is put back)", () =>
{
    string? kept = ClipText();
    try
    {
        string f = Path.Combine(dir, "ops clip"), to = Path.Combine(f, "to");
        Directory.CreateDirectory(to);
        string a = Path.Combine(f, "clip a.txt");
        File.WriteAllText(a, "a");
        True(FileOps.SetClipboardFiles(new[] { a }, cut: false) && FileOps.CanPaste, "copied");
        Is($"{a} False", FileOps.ClipboardFiles() is { } c ? $"{string.Join(",", c.Paths)} {c.Cut}" : "none", "read back");
        Is("clip a.txt", string.Join(" ", FileOps.Paste(0, to).Select(Path.GetFileName)), "pasted: a copy");
        True(File.Exists(a), "the copied file stays");
        // Into another folder: in "to" its copy would make Windows ask whether to replace it.
        string to2 = Path.Combine(f, "to2");
        Directory.CreateDirectory(to2);
        FileOps.SetClipboardFiles(new[] { a }, cut: true);
        FileOps.Paste(0, to2);
        True(!File.Exists(a) && !FileOps.CanPaste, "cut and pasted: moved, and the clipboard emptied, as Explorer does");
    }
    finally
    {
        if (kept != null) SetClipText(kept);
    }
});

Console.WriteLine("Websites in the search bar");
static string Addr(string text, Websites.Known? known = null) => Websites.Address(text, known) ?? "(none)";
static Websites.Known SitesOf(params (string Text, double Score)[] sites) =>
    new(sites.Select(s => new Websites.Site(s.Text, s.Score)).ToList(), new HashSet<string>(sites.Where(s => !s.Text.Contains('/')).Select(s => s.Text)));
static string Guessed(Websites.Known k, string typed) => Websites.Guess(k, typed) is { } s ? typed.Trim() + Websites.Rest(s, typed) : "(none)";
Test("a typed web address: a known domain, a scheme, localhost or an IP; not a file's name, two words or a number", () =>
{
    Is("https://github.com", Addr("github.com"), "github.com");
    Is("https://GitHub.COM", Addr("GitHub.COM"), "as typed, in capitals");
    Is("https://github.com/shayft/Launchpad", Addr("github.com/shayft/Launchpad"), "with a path");
    Is("https://www.example.org", Addr("www.example.org"), "www.");
    Is("https://bilibili.com", Addr(" bilibili.com "), "spaces around");
    Is("https://t.cn", Addr("t.cn"), "a short one");
    Is("https://例子.中国", Addr("例子.中国"), "in Chinese");
    Is("https://example.com:8443/x?y=1#z", Addr("example.com:8443/x?y=1#z"), "port, query and fragment");
    Is("https://news.ycombinator.com/item?id=1", Addr("https://news.ycombinator.com/item?id=1"), "with https://, as it is");
    Is("http://localhost:3000", Addr("localhost:3000"), "localhost, with http://");
    Is("http://192.168.1.1", Addr("192.168.1.1"), "an IP address");
    Is("http://127.0.0.1:8080/api", Addr("127.0.0.1:8080/api"), "an IP address with a port and a path");
    foreach (string not in new[] { "readme.md", "setup.py", "notes.one", "launchpad.exe", "node.js", "hello world", "github", "3.14", "e.g.", "D:\\temp", "C:", "a..com", "-a.com", "999.1.1.1", "localhost:abc", "https://", "github.com/a b" })
        Is("(none)", Addr(not), not);
});
Test("a domain that is also a kind of file counts only when Chrome's history knows the site", () =>
{
    Websites.Known known = new(Array.Empty<Websites.Site>(), new HashSet<string> { "notes.one", "amazon.in" });
    Is("https://notes.one", Addr("notes.one", known), "known");
    Is("https://www.amazon.in/x", Addr("www.amazon.in/x", known), "known, with www. and a path");
    Is("(none)", Addr("readme.md", known), "not known");
});
Test("e-books, Godot scripts, CUDA, PyTorch models and the like stay searches unless Chrome knows the site", () =>
{
    foreach (string file in new[] { "book.mobi", "player.gd", "main.mm", "kernel.cu", "model.pt", "scene.ma", "tool.ms", "app.as", "panel.vi", "song.re" })
        Is("(none)", Addr(file), file);
    Is("https://book.mobi", Addr("book.mobi", new(Array.Empty<Websites.Site>(), new HashSet<string> { "book.mobi" })), "a site Chrome knows");
    Is("https://example.ru", Addr("example.ru"), "a domain that isn't a kind of file is still one");
});
Test("such a domain with a path, a query or a port after it is an address, known or not (no file's name goes on so)", () =>
{
    Is("https://aka.ms/wsl", Addr("aka.ms/wsl"), "Microsoft's short link");
    Is("https://amazon.in/x", Addr("amazon.in/x"), "a path");
    Is("https://example.ai?q=1", Addr("example.ai?q=1"), "a query");
    Is("https://example.md:8443", Addr("example.md:8443"), "a port");
    Is("https://aka.ms/wsl", Websites.For("aka.ms/wsl", Websites.Known.None).Address ?? "(none)", "the bar's top row opens it");
    foreach (string file in new[] { "aka.ms", "readme.md", "tool.ms" })
        Is("(none)", Addr(file), file + ", nothing after it");
});
Test("the website guess: the most used site that begins with what was typed, from the second letter; addresses once a / is typed", () =>
{
    var k = SitesOf(("github.com", 300), ("gitee.com", 40), ("google.com", 900), ("github.com/shayft/Launchpad", 50), ("github.com/settings", 20));
    Is("(none)", Guessed(k, "g"), "one letter");
    Is("google.com", Guessed(k, "go"), "go");
    Is("github.com", Guessed(k, "gi"), "gi: the more used");
    Is("gitee.com", Guessed(k, "gite"), "gite");
    Is("GIthub.com", Guessed(k, "GI"), "capitals kept as typed");
    Is("www.github.com", Guessed(k, "www.gith"), "www. typed");
    Is("https://github.com", Guessed(k, "https://gith"), "https:// typed");
    Is("(none)", Guessed(k, "github.com"), "nothing left to fill in");
    Is("github.com/shayft/Launchpad", Guessed(k, "github.com/"), "an address on the site once / is typed");
    Is("github.com/settings", Guessed(k, "github.com/se"), "github.com/se");
    Is("(none)", Guessed(k, "gi hub"), "two words");
    Is("(none)", Guessed(k, "bing"), "nothing begins so");
});
Test("Tab fills in an address, whose row is chosen; half a known site isn't an address of its own", () =>
{
    var k = SitesOf(("github.com", 300), ("localhost:3000", 12));
    var (address, guess) = Websites.For("github.co", k);
    Is("(none)", address ?? "(none)", "github.co on the way to github.com");
    Is("github.com", guess?.Text ?? "(none)", "its guess");
    (address, guess) = Websites.For("github.com", k);
    Is("https://github.com", address ?? "(none)", "filled in");
    Is("(none)", guess?.Text ?? "(none)", "nothing more to guess");
    Is("localhost:3000", Guessed(k, "loc"), "localhost guessed with its port");
    (address, _) = Websites.For("localhost:3000", k);
    Is("http://localhost:3000", address ?? "(none)", "localhost filled in");
    (address, _) = Websites.For("example.org", Websites.Known.None);
    Is("https://example.org", address ?? "(none)", "a site Chrome doesn't know, typed whole, with guesses off");
    Is(0, BarRows.Chosen(3, true, top: true, -1, moved: false, sure: true, address: true), "a typed address's row is chosen over sure results");
    Is(1, BarRows.Chosen(3, true, top: true, -1, moved: false, sure: true, address: false), "without one, the first result as before");
});
Test("Chrome's sites: typed once, visited three times or bookmarked, scored as Chrome weighs them, icons from Favicons; a test reads only its stand-in profile", () =>
{
    string profile = Path.Combine(dir, "chrome-profile");
    Directory.CreateDirectory(profile);
    nint db = Websites.Db.Open(Path.Combine(profile, "History"), write: true);
    Websites.Db.Exec(db, "create table urls(id integer primary key, url text, title text, visit_count integer, typed_count integer, last_visit_time integer, hidden integer);" +
        "insert into urls(url, visit_count, typed_count) values ('https://github.com/', 20, 3), ('https://github.com/shayft/Launchpad', 5, 2), ('https://www.github.com/x', 4, 0)," +
        "('https://gitee.com/', 2, 0), ('https://gitlab.com/a', 3, 0), ('http://localhost:3000/', 1, 1), ('chrome://settings/', 50, 5), ('https://once.example/', 1, 0), ('file:///D:/x.html', 9, 9)");
    Websites.Db.Close(db);
    File.WriteAllText(Path.Combine(profile, "Bookmarks"), """{"roots":{"bookmark_bar":{"type":"folder","children":[{"type":"url","url":"https://gitee.com/mirrors"},{"type":"folder","children":[{"type":"url","url":"https://docs.python.org/3/"}]}]},"other":{"type":"folder","children":[]}}}""");
    db = Websites.Db.Open(Path.Combine(profile, "Favicons"), write: true);
    Websites.Db.Exec(db, "create table icon_mapping(id integer primary key, page_url text, icon_id integer); create table favicon_bitmaps(id integer primary key, icon_id integer, width integer, image_data blob);" +
        "insert into icon_mapping(page_url, icon_id) values ('https://github.com/shayft/Launchpad', 1), ('https://github.com/', 2);" +
        "insert into favicon_bitmaps(icon_id, width, image_data) values (1, 16, x'01'), (2, 16, x'0202'), (2, 32, x'030303'), (2, 128, x'04040404')");
    Websites.Db.Close(db);
    Websites.Known k = Websites.Read(profile);
    string Score(string text) => k.Sites.FirstOrDefault(s => s.Text == text) is { } s ? $"{s.Score}" : "(none)";
    Is("79", Score("github.com"), "github.com: 29 visits with www.'s, 5 typed");
    Is("25", Score("github.com/shayft/Launchpad"), "an address typed twice");
    Is("(none)", Score("github.com/x"), "an address never typed");
    Is("22", Score("gitee.com"), "visited twice, but bookmarked");
    Is("20", Score("gitee.com/mirrors"), "a bookmarked address");
    Is("3", Score("gitlab.com"), "visited three times");
    Is("11", Score("localhost:3000"), "localhost with its port, typed once");
    Is("20", Score("docs.python.org"), "a bookmark in a folder");
    Is("(none)", Score("once.example"), "visited once: not offered");
    True(k.Knows("once.example") && k.Knows("www.once.example"), "but known, for a typed address");
    True(!k.Sites.Any(s => s.Text.Contains("settings/") || s.Text.Contains("x.html")), "chrome:// and file:// left out");
    Is(3, k.IconOf("github.com")?.Length ?? 0, "the home page's icon, 32 pixels: the largest up to 64");
    Is(3, k.Sites.First(s => s.Text == "github.com/shayft/Launchpad").Icon?.Length ?? 0, "an address takes its site's icon");
    Is(0, Websites.Read(Path.Combine(dir, "no-profile")).Sites.Count, "no profile, no sites, nothing thrown");
    True(!Directory.EnumerateFiles(Path.GetTempPath(), $"launchpad-{Environment.ProcessId}-*").Any(), "the copies are deleted");
    string? chrome = Environment.GetEnvironmentVariable("LAUNCHPAD_CHROME"), data = Environment.GetEnvironmentVariable("LAUNCHPAD_CHROME_DATA");
    try
    {
        Environment.SetEnvironmentVariable("LAUNCHPAD_CHROME", Path.Combine(dir, "chrome-standin.cmd"));
        Environment.SetEnvironmentVariable("LAUNCHPAD_CHROME_DATA", null);
        Is("(none)", Websites.Profile() ?? "(none)", "a stand-in for Chrome without a stand-in profile: none, never Gu's");
        Environment.SetEnvironmentVariable("LAUNCHPAD_CHROME_DATA", profile);
        Is(profile, Websites.Profile() ?? "(none)", "the stand-in profile");
    }
    finally
    {
        Environment.SetEnvironmentVariable("LAUNCHPAD_CHROME", chrome);
        Environment.SetEnvironmentVariable("LAUNCHPAD_CHROME_DATA", data);
    }
});

try
{
    Directory.Delete(dir, true);
}
catch (IOException)
{
}
Console.WriteLine($"{passed} passed, {failed} failed, {clock.ElapsedMilliseconds} ms");
return failed;

// True when the clipboard holds something other than text (or can't be looked at), which ClipText can't keep.
static bool ClipHoldsMore()
{
    if (!ClipNative.OpenClipboard(0)) return true;
    try
    {
        // Text, its older forms Windows makes from it, and the locale that goes with them.
        for (uint f = ClipNative.EnumClipboardFormats(0); f != 0; f = ClipNative.EnumClipboardFormats(f))
            if (f is not (1 or 7 or 13 or 16)) return true;
        return false;
    }
    finally { ClipNative.CloseClipboard(); }
}

// The clipboard's text, kept while a test puts files on it.
static string? ClipText()
{
    if (!ClipNative.IsClipboardFormatAvailable(13) || !ClipNative.OpenClipboard(0)) return null;
    try
    {
        nint h = ClipNative.GetClipboardData(13);
        nint p = h == 0 ? 0 : ClipNative.GlobalLock(h);
        if (p == 0) return null;
        try { return System.Runtime.InteropServices.Marshal.PtrToStringUni(p); }
        finally { ClipNative.GlobalUnlock(h); }
    }
    finally { ClipNative.CloseClipboard(); }
}

static void SetClipText(string text)
{
    if (!ClipNative.OpenClipboard(0)) return;
    try
    {
        ClipNative.EmptyClipboard();
        byte[] bytes = System.Text.Encoding.Unicode.GetBytes(text + "\0");
        nint h = ClipNative.GlobalAlloc(2, (nuint)bytes.Length);
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, ClipNative.GlobalLock(h), bytes.Length);
        ClipNative.GlobalUnlock(h);
        ClipNative.SetClipboardData(13, h);
    }
    finally { ClipNative.CloseClipboard(); }
}

static class ClipNative
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool OpenClipboard(nint owner);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool CloseClipboard();
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool EmptyClipboard();
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint format);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern nint GetClipboardData(uint format);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern nint SetClipboardData(uint format, nint data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint EnumClipboardFormats(uint format);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] public static extern nint GlobalAlloc(uint flags, nuint bytes);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] public static extern nint GlobalLock(nint h);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] public static extern bool GlobalUnlock(nint h);
}
