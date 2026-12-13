using PersonalApps;

namespace Launchpad.Search;

/// <summary>
/// Pages of Windows Settings, for the search bar (Gu, 5 Dec 2026): "bluetooth", "蓝牙" or "lanya" offers
/// Bluetooth &amp; devices › Devices, opened by its ms-settings: address. 69 pages, named as this PC's
/// Windows names them, found by their English and Chinese names (pinyin too) and by more words in both
/// languages ("wallpaper", "深色模式"). The list is in SettingsPages.Data.cs, made from tools/settings.
/// </summary>
internal static partial class SettingsPages
{
    public sealed record Page(string Uri, string En, string Zh, string InEn, string InZh, string Words)
    {
        public string Name => Strings.Chinese ? Zh : En;

        /// <summary>The part of Settings it is in.</summary>
        public string In => Strings.Chinese ? InZh : InEn;

        /// <summary>What its opening is remembered under (see Usage), beside apps' ids and files' paths.</summary>
        public string Key { get; } = "settings:" + Uri;

        public string Address => "ms-settings:" + Uri;
    }

    /// <summary>Made at the first search: each page's names, its words as one more name, and its words between spaces (see <see cref="Weighed"/>).</summary>
    private static List<(Page Page, NameKey En, NameKey Zh, NameKey Words, string Spaced)>? _keys;

    /// <summary>
    /// Pages for what was typed, best first: from two letters or one Chinese character. A name counts
    /// from its start, a word's start or its initials; a word only from its start, and a little less.
    /// When none matches so, a loose match comes after (see <see cref="Match.Loose"/>): a name's letters
    /// in order or one slip ("bluetoth"), a word's slip.
    /// </summary>
    public static List<Page> Find(string typed, int most) => Find(typed, most, out _);

    /// <param name="proper">How many of the pages returned, from the first, match properly; the rest are loose.</param>
    public static List<Page> Find(string typed, int most, out int proper)
    {
        List<Found> found = Weighed(typed, most);
        proper = found.Count(h => h.Proper);
        return found.Select(h => h.Page).ToList();
    }

    /// <summary>A page found, with how well it matched (<see cref="Match"/>'s scale, a word's at 0.8) and how much it was used for this.</summary>
    public readonly record struct Found(Page Page, double Match, double Use, bool Proper);

    /// <summary>As <see cref="Find(string, int, out int)"/>, each with its match and use, for the search bar's one order (see BarRows).</summary>
    public static List<Found> Weighed(string typed, int most)
    {
        Typed q = typed;
        if (q.Trimmed.Length < 2 && !NameKey.HasChinese(q.Trimmed)) return new();
        _keys ??= List.Select(p => (p, NameKey.Of(p.En, false, pinyin: false), NameKey.WithPinyin(p.Zh, Pinyin), NameKey.WithPinyin(p.Words, Pinyin), " " + p.Words + " ")).ToList();
        // One or more of a page's words typed whole and in a row, whatever the case: the text between spaces, found in its words between spaces.
        string whole = " " + string.Join(' ', q.Trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
        List<(Found Hit, double Score)> hits = new();
        foreach ((Page page, NameKey en, NameKey zh, NameKey words, string spaced) in _keys)
        {
            double name = Math.Max(Match.Score(q, en), Match.Score(q, zh));
            if (name < 50) name = 0;
            double word = Match.Score(q, words);
            word = word < 65 ? 0 : 0.8 * word;
            // One of its words typed whole ("bluetooth", "wallpaper", "dark mode") is as sure as its name's start:
            // the words are chosen by hand (8 Dec 2026; counted from a word's start, they came after files so named).
            if (spaced.Contains(whole, StringComparison.OrdinalIgnoreCase)) word = Math.Max(word, 85);
            double best = Math.Max(name, word);
            bool loose = best == 0;
            if (loose) best = Math.Max(Math.Max(Match.Loose(q, en), Match.Loose(q, zh)), Match.Loose(q, words, inOrder: false));
            if (best <= 0) continue;
            double use = Usage.You(page.Key, q);
            hits.Add((new Found(page, best, use, !loose || Usage.Searched(page.Key, q)), best * (1 + use)));
        }
        return hits.OrderByDescending(h => h.Hit.Proper).ThenByDescending(h => h.Score).Take(most).Select(h => h.Hit).ToList();
    }
}
