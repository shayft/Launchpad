using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Launchpad.Search;

/// <summary>
/// Websites in the search bar (Gu, 8 Dec 2026). A typed web address opens directly (<see cref="Address"/>),
/// and the best site from Chrome's history and bookmarks shows in grey after what was typed, as in Chrome's
/// own address bar (<see cref="Guess"/>); Tab fills it in, which makes it a typed address. The sites are
/// read on this PC only, from copies of Chrome's files made in the temporary folder and deleted at once
/// (Chrome keeps its own open), through Windows' own SQLite (winsqlite3.dll), so no library is added.
/// Nothing is sent, kept on disk or logged; only how the read went is logged, never a site.
/// </summary>
internal static unsafe class Websites
{
    /// <summary>A site ("github.com") or an address on one ("github.com/shayft/Launchpad"), as shown: without "https://" or "www.".</summary>
    /// <param name="Score">How much it was used, as Chrome weighs it: a visit 1, a typed visit 10 more, a bookmark 20.</param>
    /// <param name="Icon">Its site's icon from Chrome (a PNG), or null.</param>
    public sealed record Site(string Text, double Score, byte[]? Icon = null);

    /// <summary>What was read: the sites to offer, and every site Chrome's history knows (for <see cref="Address"/>).</summary>
    public sealed class Known
    {
        public static readonly Known None = new(Array.Empty<Site>(), new HashSet<string>());

        public Known(IReadOnlyList<Site> sites, HashSet<string> hosts)
        {
            Sites = sites;
            Hosts = hosts;
        }

        public IReadOnlyList<Site> Sites { get; }

        /// <summary>Every site in the history, visited once or more, without "www.".</summary>
        public HashSet<string> Hosts { get; }

        public bool Knows(string host) => Hosts.Contains(Bare(host).ToLowerInvariant());

        public byte[]? IconOf(string host)
        {
            string h = Bare(host).ToLowerInvariant();
            foreach (Site s in Sites)
                if (s.Icon != null && string.Equals(s.Text, h, StringComparison.Ordinal)) return s.Icon;
            return null;
        }
    }

    /// <summary>Guessed from the second letter on: from the first, nearly every letter brought one (g, google.com).</summary>
    public const int GuessFrom = 2;

    // Generic top-level domains people type, and every country's. A name ending in one of these is an address.
    private static readonly HashSet<string> Domains = new((
        "com net org edu gov mil int info biz name pro mobi asia tel travel jobs app dev page io ai co me tv xyz top site " +
        "online tech store shop blog cloud live news wiki fun icu club vip art design space website world today email " +
        "network systems solutions academy agency studio media digital games game social video moe ink run link host " +
        "press red fyi one zone life love work codes tools software chat plus guru cool help center expert team inc ltd " +
        "llc company group global finance money bank law health care science education school university college " +
        "gallery photo photos pics music audio film movie tube show radio rocks ninja xin ac ad ae af ag ai al am ao aq " +
        "ar as at au aw ax az ba bb bd be bf bg bh bi bj bm bn bo br bs bt bw by bz ca cc cd cf cg ch ci ck cl cm cn cr " +
        "cu cv cw cx cy cz de dj dk dm do dz ec ee eg er es et eu fi fj fk fm fo fr ga gd ge gf gg gh gi gl gm gn gp gq " +
        "gr gs gt gu gw gy hk hm hn hr ht hu id ie il im in iq ir is it je jm jo jp ke kg kh ki km kn kp kr kw ky kz la " +
        "lb lc li lk lr ls lt lu lv ly ma mc md mg mh mk ml mm mn mo mp mq mr ms mt mu mv mw mx my mz na nc ne nf ng ni " +
        "nl no np nr nu nz om pa pe pf pg ph pk pl pm pn pr ps pt pw py qa re ro rs ru rw sa sb sc sd se sg sh si sk sl " +
        "sm sn so sr ss st su sv sx sy sz tc td tf tg th tj tk tl tm tn to tr tt tz ua ug uk us uy uz va vc ve vg vi vn " +
        "vu wf ws ye yt za zm zw").Split(' '));

    // Domains that are also kinds of file (readme.md, setup.py, notes.one, a Perl module): typed alone, an address only
    // when Chrome's history knows the site, so a file's name typed in the bar stays a search; with a path or a port after
    // it, always (aka.ms/wsl). Since 13 Dec 2026 also e-books
    // (.mobi), Godot scripts (.gd), Objective-C++ and mind maps (.mm), CUDA (.cu), PyTorch models (.pt), ActionScript (.as),
    // LabVIEW (.vi), Maya (.ma), 3ds Max scripts (.ms) and Reason (.re): book.mobi opened https://book.mobi.
    private static readonly HashSet<string> AlsoFiles = new("md py rs sh pl pm so ps cc mk ml cl am ac ai gs do in nc sv tf mo zip mov one pro mobi gd mm cu pt as vi ma ms re".Split(' '));

    /// <summary>
    /// The address to open for what was typed, or null when it isn't one: no spaces, and http:// or https:// with a
    /// host; or localhost or an IP address (opened with http://); or a name whose last part is a known domain (com,
    /// cn, io, 中国…), with a port or a path after it if wanted (opened with https://). A domain that is also a kind
    /// of file, typed with nothing after it, counts only when <paramref name="known"/> has the site.
    /// </summary>
    public static string? Address(string text, Known? known = null)
    {
        string t = text.Trim();
        if (t.Length < 3 || t.Any(char.IsWhiteSpace)) return null;
        if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(t, UriKind.Absolute, out Uri? uri) && uri.Host.Length > 0 && (uri.Host.Contains('.') || uri.IsLoopback) ? t : null;
        int end = t.IndexOfAny(HostEnd);
        string host = end < 0 ? t : t[..end];
        int colon = host.LastIndexOf(':');
        if (colon >= 0)
        {
            string port = host[(colon + 1)..];
            if (port.Length is 0 or > 5 || !port.All(char.IsAsciiDigit)) return null;
            host = host[..colon];
        }
        host = host.ToLowerInvariant();
        if (host == "localhost" || IsIPv4(host)) return "http://" + t;
        string[] labels = host.Split('.');
        if (labels.Length < 2) return null;
        foreach (string label in labels)
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-' || !label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c > 127 && char.IsLetterOrDigit(c)))
                return null;
        string top = labels[^1];
        // A domain in another script (中国, 公司) is no file's kind.
        bool word = top.All(c => c > 127 && char.IsLetter(c));
        if (!word && !Domains.Contains(top)) return null;
        // A path, query or port after it is no file's name (aka.ms/wsl, amazon.in/x): an address, known or not (15 Dec 2026;
        // they were searched for unless Chrome's history had the site).
        if (AlsoFiles.Contains(top) && end < 0 && colon < 0 && !(known?.Knows(host) ?? false)) return null;
        return "https://" + t;
    }

    private static bool IsIPv4(string host)
    {
        string[] parts = host.Split('.');
        return parts.Length == 4 && parts.All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit) && int.Parse(p) <= 255);
    }

    /// <summary>The text without "https://", "http://" and "www.".</summary>
    public static string Bare(string text)
    {
        string t = text;
        if (t.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) t = t[8..];
        else if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) t = t[7..];
        if (t.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) t = t[4..];
        return t;
    }

    /// <summary>
    /// The best site that begins with what was typed and goes on past it, or null: from the second letter, with no
    /// spaces. A site's name until a "/" is typed (github.com), then addresses on sites (github.com/shayft/…).
    /// </summary>
    public static Site? Guess(Known known, string typed)
    {
        string t = Bare(typed.Trim());
        if (t.Length < GuessFrom || typed.Trim().Any(char.IsWhiteSpace)) return null;
        bool path = t.Contains('/');
        Site? best = null;
        foreach (Site s in known.Sites)
        {
            if (s.Text.Contains('/') != path || s.Text.Length <= t.Length || !s.Text.StartsWith(t, StringComparison.OrdinalIgnoreCase)) continue;
            if (best == null || s.Score > best.Score) best = s;
        }
        return best;
    }

    /// <summary>The guess's part after what was typed: shown in grey, and added by Tab.</summary>
    public static string Rest(Site site, string typed) => site.Text[Bare(typed.Trim()).Length..];

    /// <summary>The site of an address as typed: lower case, without "https://" or "www.", with its port.</summary>
    public static string HostOf(string text)
    {
        string t = Bare(text.Trim());
        int end = t.IndexOfAny(HostEnd);
        return (end < 0 ? t : t[..end]).ToLowerInvariant();
    }

    /// <summary>
    /// What the bar makes of the text: the address Enter opens on the top row, or null; and the site shown in grey,
    /// or null. Half of a site Chrome knows (github.co, on the way to github.com) is still being typed, not an
    /// address of its own, unless Chrome knows that site too.
    /// </summary>
    public static (string? Address, Site? Guess) For(string text, Known known)
    {
        Site? guess = Guess(known, text);
        string? address = Address(text, known);
        if (address != null && guess != null && !known.Knows(HostOf(text))) address = null;
        return (address, guess);
    }

    // Reading Chrome's sites.

    private static volatile Known _current = Known.None;
    private static long _readAt = long.MinValue / 2;
    private static DateTime _historyTime, _bookmarksTime;
    private static int _reading;

    /// <summary>The sites as last read; none until the first read, or with the switch off.</summary>
    public static Known Current => _current;

    /// <summary>Takes the sites away (the switch turned off).</summary>
    public static void Forget()
    {
        _current = Known.None;
        _readAt = long.MinValue / 2;
        _historyTime = _bookmarksTime = default;
    }

    /// <summary>
    /// Reads Chrome's sites again off the window thread, if they were never read or Chrome changed its files more
    /// than five minutes after the last read. Called as the bar opens; <paramref name="done"/> runs on the reading
    /// thread when something new was read.
    /// </summary>
    public static void Refresh(Action? done = null)
    {
        if (Interlocked.Exchange(ref _reading, 1) == 1) return;
        // All of it off the window thread, the profile too: Chrome's Local State, which names it, is read whole, and was
        // read on the window thread at each opening of the bar.
        _ = Task.Run(() =>
        {
            bool tried = false;
            try
            {
                string? profile = Profile();
                if (profile == null) return;
                string history = Path.Combine(profile, "History"), bookmarks = Path.Combine(profile, "Bookmarks");
                DateTime h = File.Exists(history) ? File.GetLastWriteTimeUtc(history) : default, b = File.Exists(bookmarks) ? File.GetLastWriteTimeUtc(bookmarks) : default;
                bool never = ReferenceEquals(_current, Known.None);
                if (!never && (h == _historyTime && b == _bookmarksTime || Environment.TickCount64 - _readAt < 5 * 60_000)) return;
                tried = true;
                Known read = Read(profile);
                _current = read;
                _historyTime = h;
                _bookmarksTime = b;
                done?.Invoke();
            }
            catch (Exception e)
            {
                // How it went, never a site.
                PersonalApps.ThisApp.Log($"websites: Chrome's history wasn't read ({e.GetType().Name})");
                tried = true;
            }
            finally
            {
                if (tried) _readAt = Environment.TickCount64;
                Volatile.Write(ref _reading, 0);
            }
        });
    }

    /// <summary>
    /// Chrome's profile folder: the one Chrome last used (its Local State), else Default; null without Chrome's
    /// data. With a test's stand-in for Chrome (LAUNCHPAD_CHROME), only LAUNCHPAD_CHROME_DATA's folder: a test
    /// never reads Gu's history.
    /// </summary>
    public static string? Profile()
    {
        if (Environment.GetEnvironmentVariable("LAUNCHPAD_CHROME") is { Length: > 0 })
            return Environment.GetEnvironmentVariable("LAUNCHPAD_CHROME_DATA") is { Length: > 0 } test && Directory.Exists(test) ? test : null;
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "User Data");
        string name = "Default";
        try
        {
            string state = Path.Combine(root, "Local State");
            if (File.Exists(state))
            {
                using FileStream f = new(state, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using JsonDocument doc = JsonDocument.Parse(f);
                if (doc.RootElement.TryGetProperty("profile", out JsonElement p) && p.TryGetProperty("last_used", out JsonElement last) && last.GetString() is { Length: > 0 } used)
                    name = used;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
        string dir = Path.Combine(root, name);
        return Directory.Exists(dir) ? dir : null;
    }

    /// <summary>Reads a profile folder's History, Bookmarks and Favicons (any may be missing).</summary>
    public static Known Read(string profile)
    {
        Dictionary<string, (long Visits, long Typed, bool Marked)> hosts = new(StringComparer.Ordinal);
        Dictionary<string, (long Visits, long Typed, bool Marked)> addresses = new(StringComparer.Ordinal);

        void Count(Dictionary<string, (long Visits, long Typed, bool Marked)> into, string key, long visits, long typed, bool marked)
        {
            into.TryGetValue(key, out var was);
            into[key] = (was.Visits + visits, was.Typed + typed, was.Marked || marked);
        }

        // Each address is read into this, not into a string of its own: thousands are read, and few are kept.
        char[] chars = new char[1024];
        WithCopy(Path.Combine(profile, "History"), db => Db.Each(db, "select url, visit_count, typed_count from urls", row =>
        {
            long visits = Db.Int(row, 1), typed = Db.Int(row, 2);
            // An address counts only once typed (or bookmarked, below): most of the history's are never offered.
            if (Split(Db.Chars(row, 0, ref chars), whole: typed > 0) is not { } u) return;
            Count(hosts, u.Host, visits, typed, false);
            if (u.Address != null) Count(addresses, u.Address, visits, typed, false);
        }));

        string marks = Path.Combine(profile, "Bookmarks");
        if (File.Exists(marks))
        {
            using FileStream f = new(marks, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using JsonDocument doc = JsonDocument.Parse(f);
            void Walk(JsonElement node)
            {
                if (node.ValueKind != JsonValueKind.Object) return;
                if (node.TryGetProperty("type", out JsonElement type) && type.GetString() == "url" && node.TryGetProperty("url", out JsonElement url) && Split(url.GetString() ?? "") is { } u)
                {
                    Count(hosts, u.Host, 0, 0, true);
                    if (u.Address != null) Count(addresses, u.Address, 0, 0, true);
                }
                if (node.TryGetProperty("children", out JsonElement children) && children.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement child in children.EnumerateArray()) Walk(child);
            }
            if (doc.RootElement.TryGetProperty("roots", out JsonElement roots) && roots.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty root in roots.EnumerateObject()) Walk(root.Value);
        }

        static double Score((long Visits, long Typed, bool Marked) c) => c.Visits + 10 * c.Typed + (c.Marked ? 20 : 0);
        // Sites typed once, visited three times or bookmarked; addresses on them typed twice or bookmarked.
        List<string> offered = hosts.Where(h => h.Value.Typed >= 1 || h.Value.Visits >= 3 || h.Value.Marked).Select(h => h.Key).ToList();
        Dictionary<string, byte[]> icons = IconsOf(profile, offered);
        List<Site> sites = new(offered.Count + 32);
        foreach (string h in offered) sites.Add(new Site(h, Score(hosts[h]), icons.GetValueOrDefault(h)));
        foreach (var a in addresses)
            if (a.Value.Typed >= 2 || a.Value.Marked) sites.Add(new Site(a.Key, Score(a.Value), icons.GetValueOrDefault(a.Key[..a.Key.IndexOf('/')])));
        return new Known(sites, new HashSet<string>(hosts.Keys, StringComparer.Ordinal));
    }

    /// <summary>
    /// An http or https address's site, lower case, without "www." and with its port if not the usual one
    /// (localhost:3000); the whole address as shown (site, path and query, no "/" at the end), or null when it
    /// is only the site; and whether it is only the site (its home page).
    /// </summary>
    /// <remarks>
    /// By hand rather than with Uri: thousands of addresses are read each time, and Uri made 16 MB of passing
    /// objects for this PC's history. <paramref name="whole"/> false skips the address (the site alone is wanted).
    /// </remarks>
    private static (string Host, string? Address, bool Home)? Split(ReadOnlySpan<char> url, bool whole = true)
    {
        bool https = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!https && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return null;
        int start = https ? 8 : 7;
        int end = url[start..].IndexOfAny(HostEnd);
        if (end >= 0) end += start;
        ReadOnlySpan<char> host = end < 0 ? url[start..] : url[start..end];
        int at = host.LastIndexOf('@');
        if (at >= 0) host = host[(at + 1)..];
        if (host.EndsWith(https ? ":443" : ":80", StringComparison.Ordinal)) host = host[..^(https ? 4 : 3)];
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        if (host.IsEmpty || host[0] == ':') return null;
        string site = host.ToString().ToLowerInvariant();
        if (end < 0) return (site, null, true);
        ReadOnlySpan<char> rest = url[end..];
        int hash = rest.IndexOf('#');
        if (hash >= 0) rest = rest[..hash];
        rest = rest.TrimEnd('/');
        return rest.IsEmpty ? (site, null, true) : (site, whole ? string.Concat(site, rest) : null, false);
    }

    private static readonly char[] HostEnd = { '/', '?', '#' };

    /// <summary>
    /// Each offered site's icon, from Chrome's Favicons: the icon of its home page, else of any page on it, at
    /// the largest size up to 64 pixels.
    /// </summary>
    private static Dictionary<string, byte[]> IconsOf(string profile, List<string> sites)
    {
        Dictionary<string, byte[]> found = new(StringComparer.Ordinal);
        HashSet<string> wanted = new(sites, StringComparer.Ordinal);
        Dictionary<string, (long Id, bool Home)> iconOf = new(StringComparer.Ordinal);
        char[] chars = new char[1024];
        WithCopy(Path.Combine(profile, "Favicons"), db =>
        {
            Db.Each(db, "select page_url, icon_id from icon_mapping", row =>
            {
                if (Split(Db.Chars(row, 0, ref chars), whole: false) is not { } u || !wanted.Contains(u.Host)) return;
                bool home = u.Home;
                if (!iconOf.TryGetValue(u.Host, out var had) || home && !had.Home) iconOf[u.Host] = (Db.Int(row, 1), home);
            });
            if (iconOf.Count == 0) return;
            Dictionary<long, (int Width, byte[] Png)> best = new();
            HashSet<long> ids = new(iconOf.Values.Select(v => v.Id));
            Db.Each(db, "select icon_id, width, image_data from favicon_bitmaps", row =>
            {
                long id = Db.Int(row, 0);
                if (!ids.Contains(id)) return;
                int width = (int)Db.Int(row, 1);
                bool better = !best.TryGetValue(id, out var had) || (width <= 64 ? had.Width > 64 || width > had.Width : had.Width > 64 && width < had.Width);
                if (better && Db.Blob(row, 2) is { Length: > 0 } png) best[id] = (width, png);
            });
            foreach (var site in iconOf)
                if (best.TryGetValue(site.Value.Id, out var icon)) found[site.Key] = icon.Png;
        });
        return found;
    }

    /// <summary>
    /// Runs <paramref name="read"/> on a copy of one of Chrome's databases, made in the temporary folder and
    /// deleted at once: Chrome keeps its own open. Nothing happens when the file isn't there.
    /// </summary>
    private static void WithCopy(string file, Action<nint> read)
    {
        if (!File.Exists(file)) return;
        string copy = Path.Combine(Path.GetTempPath(), $"launchpad-{Environment.ProcessId}-{Path.GetFileName(file)}.db");
        try
        {
            using (FileStream from = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (FileStream into = new(copy, FileMode.Create, FileAccess.Write, FileShare.None))
                from.CopyTo(into);
            nint db = Db.Open(copy, write: false);
            try
            {
                read(db);
            }
            finally
            {
                Db.Close(db);
            }
        }
        finally
        {
            try
            {
                File.Delete(copy);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Windows' own SQLite (winsqlite3.dll, in every Windows 10 and 11), just as much of it as Launchpad needs.</summary>
    internal static class Db
    {
        private const int Row = 100, ReadOnly = 1, ReadWrite = 2, Create = 4;

        public static nint Open(string file, bool write)
        {
            byte[] name = Utf8(file);
            nint db;
            int result;
            fixed (byte* p = name) result = sqlite3_open_v2(p, out db, write ? ReadWrite | Create : ReadOnly, 0);
            if (result != 0)
            {
                if (db != 0) sqlite3_close(db);
                throw new IOException($"SQLite couldn't open the file ({result})");
            }
            return db;
        }

        public static void Close(nint db) => sqlite3_close(db);

        /// <summary>Runs statements that return nothing (the tests make their stand-in databases with it).</summary>
        public static void Exec(nint db, string sql)
        {
            byte[] text = Utf8(sql);
            int result;
            fixed (byte* p = text) result = sqlite3_exec(db, p, 0, 0, out nint error);
            if (result != 0) throw new IOException($"SQLite: {result}");
        }

        /// <summary>Calls <paramref name="row"/> for each row of a query.</summary>
        public static void Each(nint db, string sql, Action<nint> row)
        {
            byte[] text = Utf8(sql);
            nint statement;
            int result;
            fixed (byte* p = text) result = sqlite3_prepare_v2(db, p, -1, out statement, 0);
            if (result != 0) throw new IOException($"SQLite couldn't read the table ({result})");
            try
            {
                while (sqlite3_step(statement) == Row) row(statement);
            }
            finally
            {
                sqlite3_finalize(statement);
            }
        }

        public static string Text(nint row, int column)
        {
            nint p = sqlite3_column_text(row, column);
            return p == 0 ? "" : Marshal.PtrToStringUTF8(p, sqlite3_column_bytes(row, column));
        }

        /// <summary>A column's text decoded into <paramref name="buffer"/>, made larger when it must be, rather than into a new string.</summary>
        public static ReadOnlySpan<char> Chars(nint row, int column, ref char[] buffer)
        {
            nint p = sqlite3_column_text(row, column);
            if (p == 0) return default;
            int bytes = sqlite3_column_bytes(row, column);
            if (buffer.Length < bytes) buffer = new char[bytes];
            return buffer.AsSpan(0, Encoding.UTF8.GetChars(new ReadOnlySpan<byte>((void*)p, bytes), buffer));
        }

        public static long Int(nint row, int column) => sqlite3_column_int64(row, column);

        public static byte[]? Blob(nint row, int column)
        {
            nint p = sqlite3_column_blob(row, column);
            int n = sqlite3_column_bytes(row, column);
            if (p == 0 || n <= 0) return null;
            byte[] bytes = new byte[n];
            Marshal.Copy(p, bytes, 0, n);
            return bytes;
        }

        private static byte[] Utf8(string s)
        {
            byte[] bytes = new byte[Encoding.UTF8.GetByteCount(s) + 1];
            Encoding.UTF8.GetBytes(s, 0, s.Length, bytes, 0);
            return bytes;
        }

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_open_v2(byte* file, out nint db, int flags, nint vfs);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_close(nint db);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_exec(nint db, byte* sql, nint callback, nint argument, out nint error);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_prepare_v2(nint db, byte* sql, int bytes, out nint statement, nint tail);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_step(nint statement);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_finalize(nint statement);

        [DllImport("winsqlite3.dll")]
        private static extern nint sqlite3_column_text(nint statement, int column);

        [DllImport("winsqlite3.dll")]
        private static extern nint sqlite3_column_blob(nint statement, int column);

        [DllImport("winsqlite3.dll")]
        private static extern int sqlite3_column_bytes(nint statement, int column);

        [DllImport("winsqlite3.dll")]
        private static extern long sqlite3_column_int64(nint statement, int column);
    }
}
