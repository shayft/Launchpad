using ToolGood.Words.Pinyin;

namespace Launchpad.Search;

/// <summary>A name prepared once for matching: its words, initials and, for Chinese, full pinyin and pinyin initials.</summary>
public sealed class NameKey
{
    public string Lower = "";
    public string Stem = "";
    public string[] Words = Array.Empty<string>();
    public string Initials = "";
    public string? Pinyin;
    /// <summary>Where each character's pinyin starts in Pinyin, so "xin" in "weixin" counts as a word start.</summary>
    public int[] SyllableStarts = Array.Empty<int>();
    public string? PinyinInitials;

    /// <summary>Sort key for A to Z, with Chinese names in pinyin order.</summary>
    public string SortKey => Pinyin ?? Lower;

    private static bool _dictionaryLoaded;
    private static bool _loadedSinceTrim;

    /// <summary>True once after the dictionary was loaded: worth a memory trim to give its 40 MB back.</summary>
    public static bool TakeLoadedSinceTrim()
    {
        bool loaded = _loadedSinceTrim;
        _loadedSinceTrim = false;
        return loaded;
    }

    /// <summary>Pinyin worked out before, by name (see AppsData): a name found here needs no dictionary.</summary>
    private static readonly Dictionary<string, string[]> Known = new();
    /// <summary>The names whose pinyin was asked for since Launchpad started: the ones worth keeping.</summary>
    private static readonly HashSet<string> Used = new();

    /// <summary>Pinyin kept from before, read at start.</summary>
    public static void Remember(Dictionary<string, string[]> pinyin)
    {
        lock (Known)
        {
            foreach ((string name, string[] parts) in pinyin)
                if (name != null && parts != null && parts.Length == name.Length && parts.All(p => p != null)) Known[name] = parts;
        }
    }

    /// <summary>The pinyin of the names asked for since Launchpad started, to keep for the next start.</summary>
    public static Dictionary<string, string[]> Remembered()
    {
        lock (Known) return Used.Where(Known.ContainsKey).ToDictionary(n => n, n => Known[n]);
    }

    /// <summary>A name's pinyin, one entry per character: remembered, or from the dictionary (loading it).</summary>
    private static string[] PinyinOf(string stem)
    {
        lock (Known)
        {
            Used.Add(stem);
            if (Known.TryGetValue(stem, out string[]? known)) return known;
        }
        _dictionaryLoaded = true;
        _loadedSinceTrim = true;
        string[] parts = WordsHelper.GetPinyinList(stem, false);
        lock (Known) Known[stem] = parts;
        return parts;
    }

    /// <summary>Lets go of the pinyin dictionary (about 40 MB). It loads again by itself when a Chinese name next needs it.</summary>
    public static void ReleaseDictionary()
    {
        if (!_dictionaryLoaded) return;
        _dictionaryLoaded = false;
        WordsHelper.ClearCache();
    }

    /// <summary>
    /// <paramref name="pinyin"/> is false for This PC results: Everything 1.4 doesn't match pinyin, so
    /// Chinese file names are typed with the input method, and the dictionary stays unloaded.
    /// </summary>
    public static NameKey Of(string name, bool isFile, bool pinyin = true)
    {
        NameKey key = new() { Lower = name.ToLowerInvariant() };
        string stem = name;
        if (isFile)
        {
            int dot = name.LastIndexOf('.');
            if (dot > 0) stem = name[..dot];
        }
        key.Stem = stem.ToLowerInvariant();
        key.Words = SplitWords(stem).Select(w => w.ToLowerInvariant()).ToArray();
        key.Initials = string.Concat(key.Words.Select(w => w[0]));
        if (pinyin && name.Any(IsChinese))
        {
            // One entry per character: a Chinese character's pinyin, anything else as it is.
            string[] parts = PinyinOf(stem);
            if (parts.Length == stem.Length)
            {
                List<int> starts = new();
                System.Text.StringBuilder full = new(), first = new();
                for (int i = 0; i < stem.Length; i++)
                {
                    char c = stem[i];
                    string p = parts[i].ToLowerInvariant();
                    if (IsChinese(c) && p.Length > 0 && char.IsAsciiLetter(p[0]))
                    {
                        starts.Add(full.Length);
                        full.Append(p);
                        first.Append(p[0]);
                    }
                    else if (char.IsLetterOrDigit(c))
                    {
                        // A Latin word starts after a space, a symbol or a Chinese character.
                        if (i == 0 || !char.IsLetterOrDigit(stem[i - 1]) || IsChinese(stem[i - 1]))
                        {
                            starts.Add(full.Length);
                            first.Append(char.ToLowerInvariant(c));
                        }
                        full.Append(char.ToLowerInvariant(c));
                    }
                }
                key.Pinyin = full.ToString();
                key.SyllableStarts = starts.ToArray();
                key.PinyinInitials = first.ToString();
            }
        }
        return key;
    }

    public static bool IsChinese(char c) => c is >= '㐀' and <= '鿿' or >= '豈' and <= '﫿';

    /// <summary>Words split at spaces and punctuation, at a small letter followed by a capital, and between letters and digits.</summary>
    private static IEnumerable<string> SplitWords(string text)
    {
        System.Text.StringBuilder word = new();
        char previous = ' ';
        foreach (char c in text)
        {
            bool boundary = !char.IsLetterOrDigit(c)
                || (char.IsUpper(c) && char.IsLower(previous))
                || (char.IsDigit(c) != char.IsDigit(previous) && char.IsLetterOrDigit(previous));
            if (boundary && word.Length > 0)
            {
                yield return word.ToString();
                word.Clear();
            }
            if (char.IsLetterOrDigit(c)) word.Append(c);
            previous = c;
        }
        if (word.Length > 0) yield return word.ToString();
    }
}

/// <summary>How well a name matches what was typed: exact 100, starts with 80, a word in it starts with 65, initials 50, anywhere inside 35, only in the folder path 10.</summary>
public static class Match
{
    public static double Score(string query, NameKey key, string? folderPath = null)
    {
        string q = query.Trim().ToLowerInvariant();
        if (q.Length == 0) return 0;
        double score = Single(q, key);
        if (score == 0 && q.Contains(' '))
        {
            // Several words: each has to be found; the weakest decides.
            double weakest = 100;
            foreach (string word in q.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                double s = Single(word, key);
                if (s == 0 && folderPath != null && folderPath.Contains(word, StringComparison.OrdinalIgnoreCase)) s = 10;
                weakest = Math.Min(weakest, s);
            }
            score = weakest;
        }
        if (score == 0 && folderPath != null && folderPath.Contains(q, StringComparison.OrdinalIgnoreCase)) return 10;
        // Up to 10 more for short names, so "Notes" beats "Notes from last year's meeting".
        if (score > 10) score += 10 * Math.Min(1, q.Length / (double)Math.Max(1, key.Stem.Length));
        return score;
    }

    private static double Single(string q, NameKey k)
    {
        if (k.Stem == q || k.Lower == q) return 100;
        if (k.Lower.StartsWith(q, StringComparison.Ordinal)) return 80;
        foreach (string word in k.Words) if (word.StartsWith(q, StringComparison.Ordinal)) return 65;
        if (q.Length >= 2 && k.Initials.StartsWith(q, StringComparison.Ordinal)) return 50;
        double best = k.Lower.Contains(q, StringComparison.Ordinal) ? 35 : 0;
        // Pinyin typed in the input method's Chinese mode can come with its syllable marks ("lan'ya").
        if (q.Contains('\'')) q = q.Replace("'", "");
        if (k.Pinyin is { } py && q.Length > 0 && IsLatin(q))
        {
            if (py == q) return 100;
            if (py.StartsWith(q, StringComparison.Ordinal)) return Math.Max(best, 80);
            foreach (int start in k.SyllableStarts)
                if (start > 0 && string.CompareOrdinal(py, start, q, 0, q.Length) == 0) return Math.Max(best, 65);
            if (k.PinyinInitials != null && k.PinyinInitials.StartsWith(q, StringComparison.Ordinal)) return Math.Max(best, 50);
            if (py.Contains(q, StringComparison.Ordinal)) best = Math.Max(best, 35);
        }
        return best;
    }

    private static bool IsLatin(string q) => q.All(c => c < 128);
}
