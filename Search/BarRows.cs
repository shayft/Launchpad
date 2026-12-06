namespace Launchpad.Search;

/// <summary>
/// Which results the search bar shows, in what order, so the bar and the tests' --search use the same rules
/// (6 Dec 2026). From the top: the web search, then what matches properly (the Launchpad's items, Windows
/// Settings pages, This PC), then the guesses (letters in order, a slip: the Launchpad's, then Settings
/// pages'), then This PC rows from places rarely opened (see <see cref="Ranked.Weak"/>). Settings and This PC
/// keep two rows each when they have rows (This PC also while its first answer is on its way, so rows are only
/// added when it comes); when nothing of the Launchpad's matches properly, its best guess keeps one row, so
/// files named like an app ("pwsh" folders in AppData) can't push the app out.
/// </summary>
internal static class BarRows
{
    public enum From { Web, Local, Settings, Pc }

    public readonly record struct Row(From Source, int Index);

    /// <param name="rows">Rows in all, the web search's included.</param>
    /// <param name="localProper">How many of the Launchpad's items, from the first, match properly; <paramref name="localCount"/> in all.</param>
    /// <param name="settingsProper">The same for Settings pages.</param>
    /// <param name="pcWeak">For each This PC row, best first, whether it is from a place rarely opened.</param>
    /// <param name="pcComing">This PC was asked and hasn't answered yet.</param>
    public static List<Row> Arrange(int rows, bool web, int localProper, int localCount, int settingsProper, int settingsCount, IReadOnlyList<bool> pcWeak, bool pcComing)
    {
        List<int> strong = new(), weak = new();
        for (int i = 0; i < pcWeak.Count; i++) (pcWeak[i] ? weak : strong).Add(i);
        int room = rows - (web ? 1 : 0);
        int l = localProper, s = settingsProper, p = strong.Count;
        bool coming = pcComing && pcWeak.Count == 0;
        int pcRoom = coming ? 2 : Math.Min(p, 2);
        int guessRoom = l == 0 && localCount > 0 ? 1 : 0;
        int localShown = Math.Min(l, room - Math.Min(s, 2) - pcRoom);
        int settingsShown = Math.Max(0, Math.Min(s, room - localShown - pcRoom - guessRoom));
        int pcShown = Math.Max(0, Math.Min(p, room - localShown - settingsShown - guessRoom));
        int left = Math.Max(0, room - localShown - settingsShown - (coming ? pcRoom : pcShown));
        int looseLocal = Math.Min(localCount - l, left);
        int looseSettings = Math.Min(settingsCount - s, left - looseLocal);
        int weakShown = coming ? 0 : Math.Min(weak.Count, left - looseLocal - looseSettings);
        List<Row> order = new(rows);
        if (web) order.Add(new Row(From.Web, 0));
        for (int i = 0; i < localShown; i++) order.Add(new Row(From.Local, i));
        for (int i = 0; i < settingsShown; i++) order.Add(new Row(From.Settings, i));
        for (int i = 0; i < pcShown; i++) order.Add(new Row(From.Pc, strong[i]));
        for (int i = 0; i < looseLocal; i++) order.Add(new Row(From.Local, l + i));
        for (int i = 0; i < looseSettings; i++) order.Add(new Row(From.Settings, s + i));
        for (int i = 0; i < weakShown; i++) order.Add(new Row(From.Pc, weak[i]));
        return order;
    }

    /// <summary>
    /// The row chosen after the rows change, or -1 when there are none. The web search (on top) is chosen only
    /// when it is the one row, or when Up or a click put the choice there (<paramref name="moved"/>).
    /// </summary>
    /// <param name="top">The text changed: the top result is chosen.</param>
    /// <param name="selected">The row chosen before.</param>
    public static int Chosen(int count, bool web, bool top, int selected, bool moved)
    {
        if (count == 0) return -1;
        int first = web && count > 1 ? 1 : 0;
        if (top || selected < 0 || (selected == 0 && first == 1 && !moved)) return first;
        return Math.Min(selected, count - 1);
    }

    /// <summary>
    /// Enter on the web search waits for This PC's answer when the row is chosen only because nothing else is
    /// listed yet: the file meant may be on its way (6 Dec 2026; This PC usually answers within the 0.1 s the
    /// rows wait for it, not always). Chosen with Up or a click, it searches at once.
    /// </summary>
    public static bool EnterWaits(bool webChosen, bool moved, bool pcComing) => webChosen && !moved && pcComing;
}
