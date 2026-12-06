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
        public string Key => "settings:" + Uri;

        public string Address => "ms-settings:" + Uri;
    }

    /// <summary>Made at the first search: each page's names, and its words as one more name.</summary>
    private static List<(Page Page, NameKey En, NameKey Zh, NameKey Words)>? _keys;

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
        proper = 0;
        string q = typed.Trim();
        if (q.Length < 2 && !q.Any(NameKey.IsChinese)) return new();
        _keys ??= List.Select(p => (p, NameKey.Of(p.En, false, pinyin: false), NameKey.WithPinyin(p.Zh, Pinyin), NameKey.WithPinyin(p.Words, Pinyin))).ToList();
        List<(Page Page, bool Proper, double Score)> hits = new();
        foreach ((Page page, NameKey en, NameKey zh, NameKey words) in _keys)
        {
            double name = Math.Max(Match.Score(q, en), Match.Score(q, zh));
            if (name < 50) name = 0;
            double word = Match.Score(q, words);
            word = word < 65 ? 0 : 0.8 * word;
            double best = Math.Max(name, word);
            bool loose = best == 0;
            if (loose) best = Math.Max(Math.Max(Match.Loose(q, en), Match.Loose(q, zh)), Match.Loose(q, words, inOrder: false));
            if (best > 0) hits.Add((page, !loose || Usage.Searched(page.Key, q), best * (1 + Usage.You(page.Key, q))));
        }
        List<(Page Page, bool Proper, double Score)> found = hits.OrderByDescending(h => h.Proper).ThenByDescending(h => h.Score).Take(most).ToList();
        proper = found.Count(h => h.Proper);
        return found.Select(h => h.Page).ToList();
    }
}
