#:package ToolGood.Words.Pinyin@3.1.0.4

// Writes Search/SettingsPages.Data.cs from pages.tsv: the pages, and the pinyin of every Chinese name
// and search word, worked out by the same library Launchpad uses for app names, so the search bar never
// loads its 40 MB dictionary for them. From the project folder:
//   dotnet run -c Release --file tools/settings/make.cs -- tools/settings/pages.tsv Search/SettingsPages.Data.cs
using System.Text;
using ToolGood.Words.Pinyin;

string[] lines = File.ReadAllLines(args[0], Encoding.UTF8).Where(l => l.Trim().Length > 0).ToArray();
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
StringBuilder pages = new(), pinyin = new();
SortedSet<string> chinese = new(StringComparer.Ordinal);
foreach (string line in lines)
{
    string[] f = line.Split('\t');
    string words = f.Length > 5 ? f[5].Trim() : "";
    pages.AppendLine($"        new(\"{Esc(f[0])}\", \"{Esc(f[1])}\", \"{Esc(f[2])}\", \"{Esc(f[3])}\", \"{Esc(f[4])}\", \"{Esc(words)}\"),");
    if (f[2].Any(IsChinese)) chinese.Add(f[2]);
    foreach (string w in words.Split(' ', StringSplitOptions.RemoveEmptyEntries)) if (w.Any(IsChinese)) chinese.Add(w);
}
// Words the library reads with the wrong one of a character's two sounds.
Dictionary<string, string> fixes = new() { ["重命名"] = "chong ming ming", ["重置"] = "chong zhi", ["重装"] = "chong zhuang", ["分辨率"] = "fen bian lv", ["产品密钥"] = "chan pin mi yao" };
foreach (string c in chinese) pinyin.AppendLine($"        [\"{Esc(c)}\"] = \"{(fixes.TryGetValue(c, out string? fixedUp) ? fixedUp : Tokens(c))}\",");
string code = $$"""
// Made by tools/settings/make.cs from tools/settings/pages.tsv: Windows' own page names (read from the
// Settings app with read-titles.ps1 on 5 Dec 2026), the pinyin worked out by ToolGood.Words.Pinyin as
// for app names. Change the list there and make this file again, rather than editing it by hand.
namespace Launchpad.Search;

internal static partial class SettingsPages
{
    /// <summary>Address after ms-settings:, English and Chinese names, the part of Settings it is in (both languages), and more words it is found by.</summary>
    private static readonly Page[] List =
    {
{{pages.ToString().TrimEnd()}}
    };

    /// <summary>The pinyin of each Chinese name and word: a syllable per character, a Latin word as one piece.</summary>
    private static readonly Dictionary<string, string> Pinyin = new()
    {
{{pinyin.ToString().TrimEnd()}}
    };
}

""";
File.WriteAllText(args[1], code.Replace("\r\n", "\n"), new UTF8Encoding(false));
Console.WriteLine($"{lines.Length} pages, {chinese.Count} Chinese names and words");
