namespace Launchpad.Search;

/// <summary>
/// Which results the search bar shows, in what order, so the bar and the tests' --search use the same rules.
/// One list from the surest to the least sure (Gu, 8 Dec 2026), under the web search's row: six in view and
/// the rest by scrolling. How sure is how the name matched (exactly, from its start, from a word's start or by
/// its initials, inside a word, or only as a guess: letters in order, a slip) and where it is from: an item on
/// the Launchpad counts two steps surer, a Settings page one, as Gu put the one there and Windows names the
/// other, where a file of the same name is often a stray (a "Chrome" folder, chrome.png: by the name alone,
/// 39 of 54 test words came first in the bar, against 50 before). Then This PC rows from places rarely
/// opened, and last those Gu would never open (see <see cref="Places"/>), which come only when nothing else
/// does. Among equals: the Launchpad's items, then Settings pages, then This PC; then how much each was used
/// for this; then how well it matched. Use only orders equals, as much of the history is tests (Gu, 8 Dec
/// 2026). Before 8 Dec, Settings and This PC kept two rows each and the rows were six in all.
/// </summary>
internal static class BarRows
{
    public enum From { Web, Local, Settings, Pc }

    public readonly record struct Row(From Source, int Index);

    /// <summary>A result as the bar weighs it.</summary>
    /// <param name="Index">Its place in its own list (the Launchpad's, Settings', This PC's).</param>
    /// <param name="Match">How its name matched, on <see cref="Match"/>'s scale, other names and a Settings page's words as counted there.</param>
    /// <param name="Use">How much it was used for this text (Usage.You, and Windows' Recent files for This PC).</param>
    /// <param name="Weak">A This PC row from a place rarely opened, or matched only inside a word, and never opened (Ranked.Weak).</param>
    /// <param name="Clutter">A This PC row Gu would never open (Ranked.Clutter).</param>
    public readonly record struct Candidate(From Source, int Index, double Match, double Use, bool Weak = false, bool Clutter = false);

    /// <summary>Results in view under the web search's row; the rest are reached by scrolling.</summary>
    public const int InView = 6;

    /// <summary>Results in all, the web search's row not counted.</summary>
    public const int Most = 30;

    /// <summary>How sure a result is, 6 (the name exactly) down to -1 (a place Gu would never open).</summary>
    public static int Sureness(Candidate c) =>
        c.Clutter ? -1 : c.Weak ? 0 : c.Match >= 100 ? 6 : c.Match >= 80 ? 5 : c.Match >= 65 ? 4 : c.Match >= 50 ? 3 : c.Match >= 35 ? 2 : 1;

    /// <summary>Sure enough for Enter: a match of the name, or a guess at one; not a This PC row from a place rarely opened.</summary>
    public static bool Sure(Candidate c) => Sureness(c) >= 1;

    /// <summary>Where it stands in the list: how sure, two steps more for the Launchpad's items and one for Settings pages.</summary>
    public static int Rank(Candidate c)
    {
        int sure = Sureness(c);
        return sure < 1 ? sure : sure + c.Source switch { From.Local => 2, From.Settings => 1, _ => 0 };
    }

    /// <summary>The rows from the top: the web search's (when something is typed), then the results, surest first.</summary>
    public static List<Row> Order(bool web, IEnumerable<Candidate> found)
    {
        List<Row> order = new(Most + 1);
        if (web) order.Add(new Row(From.Web, 0));
        order.AddRange(found
            .OrderByDescending(Rank)
            .ThenBy(c => c.Source)
            .ThenByDescending(c => c.Use)
            .ThenByDescending(c => c.Match)
            .ThenBy(c => c.Index)
            .Take(Most)
            .Select(c => new Row(c.Source, c.Index)));
        return order;
    }

    /// <summary>
    /// The row chosen after the rows change, or -1 when there are none. The web search (on top) is chosen when it
    /// is the one row, when no result is sure (see <see cref="Sure"/>: Enter then searches the web rather than open
    /// a file from a place rarely opened, 8 Dec 2026), or when Up or a click put the choice there (<paramref name="moved"/>).
    /// </summary>
    /// <param name="top">The text changed: the top result is chosen.</param>
    /// <param name="selected">The row chosen before.</param>
    /// <param name="sure">Some result is sure.</param>
    /// <param name="address">What was typed is a web address: the top row opens it, and is chosen (8 Dec 2026).</param>
    public static int Chosen(int count, bool web, bool top, int selected, bool moved, bool sure = true, bool address = false)
    {
        if (count == 0) return -1;
        int first = web && count > 1 && sure && !address ? 1 : 0;
        if (top || selected < 0 || (selected == 0 && first == 1 && !moved)) return first;
        return Math.Min(selected, count - 1);
    }

    /// <summary>
    /// Enter on the web search waits for This PC's answer when the row is chosen only because nothing sure is
    /// listed yet: the file meant may be on its way (6 Dec 2026; This PC usually answers within the 0.1 s the
    /// rows wait for it, not always). Chosen with Up or a click, it searches at once.
    /// </summary>
    public static bool EnterWaits(bool webChosen, bool moved, bool pcComing) => webChosen && !moved && pcComing;
}
