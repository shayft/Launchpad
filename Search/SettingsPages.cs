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
    /// </summary>
    public static List<Page> Find(string typed, int most)
    {
        string q = typed.Trim();
        if (q.Length < 2 && !q.Any(NameKey.IsChinese)) return new();
        _keys ??= List.Select(p => (p, NameKey.Of(p.En, false, pinyin: false), WithPinyin(p.Zh), WithPinyin(p.Words))).ToList();
        List<(Page Page, double Score)> hits = new();
        foreach ((Page page, NameKey en, NameKey zh, NameKey words) in _keys)
        {
            double name = Math.Max(Match.Score(q, en), Match.Score(q, zh));
            if (name < 50) name = 0;
            double word = Match.Score(q, words);
            word = word < 65 ? 0 : 0.8 * word;
            double best = Math.Max(name, word);
            if (best > 0) hits.Add((page, best * (1 + Usage.You(page.Key, q))));
        }
        return hits.OrderByDescending(h => h.Score).Take(most).Select(h => h.Page).ToList();
    }

    /// <summary>A name or a run of words with its pinyin from the list, never from the dictionary.</summary>
    private static NameKey WithPinyin(string text)
    {
        NameKey key = NameKey.Of(text, false, pinyin: false);
        if (!text.Any(NameKey.IsChinese)) return key;
        // A name is listed whole, spaces and all ("笔和 Windows Ink"); a run of words word by word, a Latin
        // word standing for itself.
        IEnumerable<string> pieces = Pinyin.TryGetValue(text, out string? whole)
            ? whole.Split(' ')
            : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).SelectMany(w => Pinyin.TryGetValue(w, out string? py) ? py.Split(' ') : new[] { w.ToLowerInvariant() });
        System.Text.StringBuilder full = new(), first = new();
        List<int> starts = new();
        foreach (string piece in pieces)
        {
            if (piece.Length == 0) continue;
            starts.Add(full.Length);
            full.Append(piece);
            first.Append(piece[0]);
        }
        key.Pinyin = full.ToString();
        key.SyllableStarts = starts.ToArray();
        key.PinyinInitials = first.ToString();
        return key;
    }
}
