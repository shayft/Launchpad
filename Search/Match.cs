using System.Text;
using ToolGood.Words.Pinyin;

namespace Launchpad.Search;

/// <summary>A name prepared once for matching: its words, initials and, for Chinese, full pinyin and pinyin initials.</summary>
public sealed class NameKey
{
    public string Lower = "";
    public string Stem = "";
    public string[] Words = Array.Empty<string>();
    /// <summary>Where each of <see cref="Words"/> starts in the name, so a word nearer the front counts a little more.</summary>
    public int[] WordAt = Array.Empty<int>();
    public string Initials = "";
    public string? Pinyin;
    /// <summary>Where each character's pinyin starts in Pinyin, so "xin" in "weixin" counts as a word start.</summary>
    public int[] SyllableStarts = Array.Empty<int>();
    public string? PinyinInitials;

    /// <summary>Sort key for A to Z, with Chinese names in pinyin order.</summary>
    public string SortKey => Pinyin ?? Lower;

    private string? _letters;
    private bool[]? _letterStarts, _syllableFlags;

    /// <summary>
    /// The name's letters and digits run together ("visualstudiocode"), made at the first loose match (see
    /// <see cref="Match.Loose"/>), as most names never need it.
    /// </summary>
    internal string Letters
    {
        get
        {
            if (_letters == null) MakeLetters();
            return _letters!;
        }
    }

    /// <summary>For each of <see cref="Letters"/>, whether a word starts there; each Chinese character starts one.</summary>
    internal bool[] LetterStarts
    {
        get
        {
            if (_letters == null) MakeLetters();
            return _letterStarts!;
        }
    }

    /// <summary>For each letter of <see cref="Pinyin"/>, whether a syllable (or a Latin word) starts there.</summary>
    internal bool[] SyllableFlags
    {
        get
        {
            if (_syllableFlags == null)
            {
                bool[] flags = new bool[Pinyin?.Length ?? 0];
                foreach (int start in SyllableStarts)
                    if (start >= 0 && start < flags.Length) flags[start] = true;
                _syllableFlags = flags;
            }
            return _syllableFlags;
        }
    }

    private void MakeLetters()
    {
        string letters = string.Concat(Words);
        bool[] starts = new bool[letters.Length];
        int at = 0;
        foreach (string word in Words)
            for (int i = 0; i < word.Length; i++, at++)
                starts[at] = i == 0 || IsChinese(word[i]) || IsChinese(word[i - 1]);
        _letterStarts = starts;
        _letters = letters;
    }

    /// <summary>
    /// A key for a name or a run of words whose pinyin comes from a list, never from the dictionary: listed
    /// whole, spaces and all ("笔和 Windows Ink"), or word by word, a Latin word standing for itself.
    /// </summary>
    internal static NameKey WithPinyin(string text, IReadOnlyDictionary<string, string> pinyin)
    {
        NameKey key = Of(text, false, pinyin: false);
        if (!HasChinese(text)) return key;
        IEnumerable<string> pieces = pinyin.TryGetValue(text, out string? whole)
            ? whole.Split(' ')
            : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).SelectMany(w => pinyin.TryGetValue(w, out string? py) ? py.Split(' ') : new[] { w.ToLowerInvariant() });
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
        // Lowered once: the stem and the words are pieces of it (lower case keeps every character in its place).
        string lower = name.ToLowerInvariant();
        int dot = isFile ? name.LastIndexOf('.') : -1;
        string stem = dot > 0 ? name[..dot] : name;
        NameKey key = new() { Lower = lower, Stem = dot > 0 ? lower[..dot] : lower };
        key.SplitWords(stem);
        if (pinyin && HasChinese(name))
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

    /// <summary>Whether any character is Chinese (see <see cref="IsChinese"/>).</summary>
    public static bool HasChinese(ReadOnlySpan<char> text) => text.ContainsAnyInRange('㐀', '鿿') || text.ContainsAnyInRange('豈', '﫿');

    /// <summary>
    /// The stem's words, each with where it starts, and their initials: split at spaces and punctuation, at a small
    /// letter followed by a capital, and between letters and digits (so "2024" is a word of 年度报告2024, where Listary
    /// counts digits as part of the word before). Each word is its piece of <see cref="Stem"/>, already in lower case.
    /// </summary>
    private void SplitWords(string text)
    {
        Span<int> starts = text.Length <= 256 ? stackalloc int[text.Length] : new int[text.Length];
        Span<int> ends = text.Length <= 256 ? stackalloc int[text.Length] : new int[text.Length];
        int count = 0, start = -1;
        char previous = ' ';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool letter = char.IsLetterOrDigit(c);
            if (start >= 0 && (!letter || (char.IsUpper(c) && char.IsLower(previous)) || (char.IsDigit(c) != char.IsDigit(previous) && char.IsLetterOrDigit(previous))))
            {
                starts[count] = start;
                ends[count++] = i;
                start = -1;
            }
            if (letter && start < 0) start = i;
            previous = c;
        }
        if (start >= 0)
        {
            starts[count] = start;
            ends[count++] = text.Length;
        }
        Words = new string[count];
        WordAt = starts[..count].ToArray();
        Span<char> initials = count <= 256 ? stackalloc char[count] : new char[count];
        for (int w = 0; w < count; w++)
        {
            Words[w] = Stem.Substring(starts[w], ends[w] - starts[w]);
            initials[w] = Stem[starts[w]];
        }
        Initials = new string(initials);
    }
}

/// <summary>
/// What was typed, prepared once for all the names it is matched against (see <see cref="Match"/>): trimmed, in
/// lower case, its words and its letters alone. A string becomes one by itself; a search makes one and passes it
/// on, so the text isn't prepared again for each name.
/// </summary>
public sealed class Typed
{
    /// <summary>As typed, without the spaces around it.</summary>
    public readonly string Trimmed;
    /// <summary><see cref="Trimmed"/> in lower case.</summary>
    public readonly string Text;
    /// <summary>The words of <see cref="Text"/> when there are several; none for one.</summary>
    public readonly string[] Words;
    /// <summary>Its letters and digits alone, in lower case: no spaces, marks or syllable apostrophes.</summary>
    public readonly string Letters;
    /// <summary>Whether <see cref="Letters"/> are all Latin.</summary>
    public readonly bool Latin;

    public Typed(string typed)
    {
        Trimmed = typed.Trim();
        Text = Trimmed.ToLowerInvariant();
        Words = Text.Contains(' ') ? Text.Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
        Letters = new string(Text.Where(char.IsLetterOrDigit).ToArray());
        Latin = Ascii.IsValid(Letters);
    }

    public static implicit operator Typed(string typed) => new(typed);
}

/// <summary>
/// How well a name matches what was typed. Proper matches: exact 100, starts with 80 (spaces not counted
/// too), a word in it starts with 65 (up to 2 more the nearer the front), initials or the starts of its
/// words 50 ("vsc", "vscode"), anywhere inside 35, each with up to 10 more for a short name. Loose matches, from
/// <see cref="Loose"/>: the letters in order 15 to 30, one slip 12 to 14. Only in the folder path: 10
/// (This PC). A loose match always comes after the proper ones, whatever the use (see
/// <see cref="LocalSearch"/>): the steps of PowerToys' Command Palette, with the slips Windows' own search
/// box forgives since July 2026 ("utlook" finds Outlook).
/// </summary>
public static class Match
{
    /// <summary>Proper matches score this or more.</summary>
    public const double Proper = 35;

    /// <summary>
    /// A loose match of a name, for when no proper one was found: the letters typed (3 or more, spaces and
    /// marks not counted) in order, the first at the start of a word or pinyin syllable ("vscode" for Visual
    /// Studio Code, "tbgjx" for 图吧工具箱); or, from 4 letters, one wrong, missing, extra or swapped letter
    /// (two from 8) from the start of a word ("chorme", "exel"), the first letter right below 6. 0 when
    /// neither. <paramref name="inOrder"/> false allows only the slip (for a long run of words, whose
    /// scattered letters would match almost anything).
    /// </summary>
    public static double Loose(Typed typed, NameKey key, bool inOrder = true)
    {
        string q = typed.Letters;
        if (q.Length < 3) return 0;
        double best = 0;
        if (inOrder)
        {
            best = InOrder(q, key.Letters, key.LetterStarts, strict: false);
            if (key.Pinyin is { } py && typed.Latin) best = Math.Max(best, InOrder(q, py, key.SyllableFlags, strict: true));
        }
        if (best == 0 && q.Length >= 4 && typed.Latin && Slipped(q, key.Letters, key.LetterStarts, out bool atStart)) best = atStart ? 14 : 12;
        return best;
    }

    /// <summary>
    /// The letters of <paramref name="q"/> in order in <paramref name="text"/>, the first where a word starts;
    /// with <paramref name="strict"/> (pinyin), each letter either goes on from the one before or starts a
    /// syllable, as mixed pinyin is typed ("tubagj"), so "bili" doesn't find 步骤记录器 (bu zhou ji lu qi).
    /// Scored as Command Palette scores them: each letter 1, 5 more for each letter before it in an unbroken
    /// run, 8 more at the name's start and 4 at a word's. The best placing, as a loose score from 15 to 30
    /// (30 being the whole run from the name's start), or 0.
    /// </summary>
    private static double InOrder(string q, string text, bool[] starts, bool strict)
    {
        int m = q.Length, n = text.Length;
        if (n < m) return 0;
        Span<int> score = n <= 256 ? stackalloc int[n] : new int[n];
        Span<int> run = n <= 256 ? stackalloc int[n] : new int[n];
        score.Clear();
        run.Clear();
        int best = 0;
        for (int qi = 0; qi < m; qi++)
        {
            char c = q[qi];
            // left: the best score so far in this row; diag: the row before, one letter back.
            int left = 0, diag = 0, diagRun = 0;
            for (int ti = 0; ti < n; ti++)
            {
                int up = score[ti], upRun = run[ti];
                int letter = 0;
                if (text[ti] == c && (qi == 0 ? starts[ti] : diag > 0 && (!strict || starts[ti] || diagRun > 0)))
                    letter = 1 + 5 * diagRun + (ti == 0 ? 8 : starts[ti] ? 4 : 0);
                if (letter > 0 && diag + letter >= left)
                {
                    left = diag + letter;
                    score[ti] = left;
                    run[ti] = diagRun + 1;
                }
                else
                {
                    score[ti] = left;
                    run[ti] = 0;
                }
                diag = up;
                diagRun = upRun;
            }
            if (left == 0) return 0;
            best = left;
        }
        // The most there is: every letter in one run from the name's start.
        int most = 8 + m + 5 * m * (m - 1) / 2;
        return 15 + 15 * Math.Min(1.0, best / (double)most);
    }

    /// <summary>
    /// From the start of some word of <paramref name="text"/>, its next letters are <paramref name="q"/> but
    /// for one slip (two from 8 letters): a letter wrong, missing, extra, or two swapped. Below 6 letters the
    /// first must be right, or "test" would find "best".
    /// </summary>
    private static bool Slipped(string q, string text, bool[] starts, out bool atStart)
    {
        atStart = false;
        int most = q.Length >= 8 ? 2 : 1;
        for (int s = 0; s < text.Length; s++)
        {
            if (!starts[s]) continue;
            if (q.Length < 6 && text[s] != q[0]) continue;
            for (int length = q.Length - most; length <= q.Length + most; length++)
            {
                if (length < 1 || s + length > text.Length) continue;
                if (Slips(q, text.AsSpan(s, length), most) <= most)
                {
                    atStart = s == 0;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Letters added, dropped, changed or two swapped to make one into the other (optimal string alignment), counted up to <paramref name="most"/> + 1.</summary>
    private static int Slips(string a, ReadOnlySpan<char> b, int most)
    {
        int n = a.Length, m = b.Length;
        if (Math.Abs(n - m) > most) return most + 1;
        Span<int> row0 = stackalloc int[m + 1], row1 = stackalloc int[m + 1], row2 = stackalloc int[m + 1];
        for (int j = 0; j <= m; j++) row1[j] = j;
        for (int i = 1; i <= n; i++)
        {
            row2[0] = i;
            int least = i;
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int d = Math.Min(Math.Min(row1[j] + 1, row2[j - 1] + 1), row1[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d = Math.Min(d, row0[j - 2] + 1);
                row2[j] = d;
                least = Math.Min(least, d);
            }
            if (least > most) return most + 1;
            // Roll the rows: two back, one back, this one.
            Span<int> spare = row0;
            row0 = row1;
            row1 = row2;
            row2 = spare;
        }
        return row1[m];
    }

    public static double Score(Typed typed, NameKey key, string? folderPath = null)
    {
        string q = typed.Text;
        if (q.Length == 0) return 0;
        double score = Single(q, key);
        if (score == 0 && typed.Words.Length > 0)
        {
            // Several words: each has to be found; the weakest decides.
            double weakest = 100;
            foreach (string word in typed.Words)
            {
                double s = Single(word, key);
                if (s == 0 && folderPath != null && folderPath.Contains(word, StringComparison.OrdinalIgnoreCase)) s = 10;
                weakest = Math.Min(weakest, s);
            }
            score = weakest;
        }
        if (score == 0 && q.Length >= 3)
        {
            // The name typed without its spaces ("visualstudio", "gitbash") is the name, not a guess.
            string letters = typed.Letters;
            if (letters.Length >= 3 && key.Letters.StartsWith(letters, StringComparison.Ordinal)) score = letters.Length == key.Letters.Length ? 100 : 80;
            // The starts of its words, each as long as wanted ("vscode" for Visual Studio Code, "vstudio"): as
            // sure as the initials (6 Dec 2026). Not pinyin's: "bizhi" would find 鼠标指针 by bi(ao) zhi.
            else if (letters.Length >= 3 && InOrder(letters, key.Letters, key.LetterStarts, strict: true) > 0) score = 50;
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
        // The first word that starts so, up to 2 more the nearer the front it is, a tenth less for each character before
        // it (12 Dec 2026, from Listary's order): "report" finds weekly-report-draft before final-draft-report. Never
        // under 65, which the search bar and other names take as a word's start, nor near the name's start (80).
        for (int i = 0; i < k.Words.Length; i++)
            if (k.Words[i].StartsWith(q, StringComparison.Ordinal)) return 65 + Math.Max(0, 2 - 0.1 * (i < k.WordAt.Length ? k.WordAt[i] : 0));
        if (q.Length >= 2 && k.Initials.StartsWith(q, StringComparison.Ordinal)) return 50;
        double best = k.Lower.Contains(q, StringComparison.Ordinal) ? 35 : 0;
        // Pinyin typed in the input method's Chinese mode can come with its syllable marks ("lan'ya").
        if (q.Contains('\'')) q = q.Replace("'", "");
        if (k.Pinyin is { } py && q.Length > 0 && Ascii.IsValid(q))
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
}
