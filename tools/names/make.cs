#:package ToolGood.Words.Pinyin@3.1.0.4

// Writes Search/OtherNames.Data.cs from windows.tsv (read from Windows by read-names.ps1) and more.tsv (by
// hand): each app's English and Chinese names and more words, with the pinyin of every Chinese name and word
// worked out by the same library Launchpad uses for app names, so the search never loads its 40 MB
// dictionary for them. A name read from Windows wins over one written by hand. From the project folder:
//   dotnet run -c Release --file tools/names/make.cs -- tools/names Search/OtherNames.Data.cs
using System.Text;
using ToolGood.Words.Pinyin;

static bool IsChinese(char c) => c is >= '㐀' and <= '鿿' or >= '豈' and <= '﫿';
static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
// Syllables for Chinese characters, a Latin word as one piece: as NameKey makes them.
static string Tokens(string s)
{
    string[] parts = WordsHelper.GetPinyinList(s, false);
    List<string> tokens = new();
    StringBuilder word = new();
    for (int i = 0; i < s.Length; i++)
    {
        char c = s[i];
        if (IsChinese(c))
        {
            if (word.Length > 0) { tokens.Add(word.ToString()); word.Clear(); }
            tokens.Add(parts[i].ToLowerInvariant());
        }
        else if (char.IsLetterOrDigit(c)) word.Append(char.ToLowerInvariant(c));
        else if (word.Length > 0) { tokens.Add(word.ToString()); word.Clear(); }
    }
    if (word.Length > 0) tokens.Add(word.ToString());
    return string.Join(' ', tokens);
}
IEnumerable<string[]> Rows(string file) => File.ReadAllLines(Path.Combine(args[0], file), Encoding.UTF8)
    .Where(l => l.Trim().Length > 0 && !l.StartsWith('#')).Select(l => l.Split('\t'));
static string At(string[] f, int i) => f.Length > i ? f[i].Trim() : "";
SortedDictionary<string, (string En, string Zh, string Words)> names = new(StringComparer.OrdinalIgnoreCase);
foreach (string[] f in Rows("more.tsv")) names[f[0]] = (At(f, 1), At(f, 2), At(f, 3));
foreach (string[] f in Rows("windows.tsv"))
{
    string words = names.TryGetValue(f[0], out var known) ? known.Words : "";
    names[f[0]] = (At(f, 1), At(f, 2), words);
}
StringBuilder list = new(), pinyin = new();
SortedSet<string> chinese = new(StringComparer.Ordinal);
foreach ((string key, (string en, string zh, string words)) in names)
{
    list.AppendLine($"        [\"{Esc(key)}\"] = new(\"{Esc(en)}\", \"{Esc(zh)}\", \"{Esc(words)}\"),");
    foreach (string text in new[] { en, zh }) if (text.Any(IsChinese)) chinese.Add(text);
    foreach (string w in words.Split(' ', StringSplitOptions.RemoveEmptyEntries)) if (w.Any(IsChinese)) chinese.Add(w);
}
// Words the library reads with the wrong one of a character's sounds.
Dictionary<string, string> fixes = new()
{
    ["网易云音乐"] = "wang yi yun yin yue", ["QQ音乐"] = "qq yin yue", ["音乐"] = "yin yue", ["命令行"] = "ming ling hang", ["事件查看器"] = "shi jian cha kan qi",
};
foreach (string c in chinese) pinyin.AppendLine($"        [\"{Esc(c)}\"] = \"{(fixes.TryGetValue(c, out string? fixedUp) ? fixedUp : Tokens(c))}\",");
string code = $$"""
// Made by tools/names/make.cs from tools/names/windows.tsv (read from Windows by read-names.ps1) and
// tools/names/more.tsv (by hand), the pinyin worked out by ToolGood.Words.Pinyin as for app names. Change
// the lists there and make this file again, rather than editing it by hand.
namespace Launchpad.Search;

internal static partial class OtherNames
{
    /// <summary>By app id (app:...) or program (file:...): its English and Chinese names, and more words it is found by.</summary>
    private static readonly Dictionary<string, Names> List = new(StringComparer.OrdinalIgnoreCase)
    {
{{list.ToString().TrimEnd()}}
    };

    /// <summary>The pinyin of each Chinese name and word: a syllable per character, a Latin word as one piece.</summary>
    private static readonly Dictionary<string, string> Pinyin = new()
    {
{{pinyin.ToString().TrimEnd()}}
    };
}

""";
File.WriteAllText(args[1], code.Replace("\r\n", "\n"), new UTF8Encoding(false));
Console.WriteLine($"{names.Count} apps, {chinese.Count} Chinese names and words");
