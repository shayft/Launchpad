using Launchpad.Model;

namespace Launchpad.Search;

/// <summary>The Launchpad's own items for what was typed, for the Launchpad's search field and the search bar alike.</summary>
internal static class LocalSearch
{
    /// <summary>
    /// By name, full pinyin and initials, and by other names (see <see cref="OtherNames"/>), items inside
    /// folders included and hidden ones left out, best first by Match × (1 + You), the shorter name first
    /// when even. Proper matches come first, then the loose ones (letters in order, a slip), whatever the use:
    /// a guess never goes above something that really matches, unless it was opened after typing this before.
    /// <paramref name="folders"/> false leaves out the Launchpad's own folders.
    /// </summary>
    public static List<Item> Find(Board board, string text, int most, bool folders = true) => Find(board, text, most, out _, folders);

    /// <param name="proper">How many of the items returned, from the first, match properly; the rest are loose.</param>
    public static List<Item> Find(Board board, string text, int most, out int proper, bool folders = true)
    {
        List<Found> best = Weighed(board, text, most, folders);
        proper = best.Count(h => h.Proper);
        return best.ConvertAll(h => h.Item);
    }

    /// <summary>An item found, with how well its name matched (<see cref="Match"/>'s scale) and how much it was used for this.</summary>
    public readonly record struct Found(Item Item, double Match, double Use, bool Proper);

    /// <summary>As <see cref="Find(Board, string, int, out int, bool)"/>, each with its match and use, for the search bar's one order (see BarRows).</summary>
    public static List<Found> Weighed(Board board, string text, int most, bool folders = true)
    {
        Typed typed = text;
        HashSet<string> hidden = new(board.Layout.Hidden, StringComparer.OrdinalIgnoreCase);
        HashSet<string> placed = new(board.AllPlacedIds(), StringComparer.OrdinalIgnoreCase);
        List<(Found Hit, double Score)> hits = new();
        foreach (Item item in board.Items.Values)
        {
            if ((!folders && item.Kind == ItemKind.Folder) || hidden.Contains(item.Id) || !placed.Contains(item.Id)) continue;
            double match = OtherNames.Score(typed, item);
            if (match <= 0) continue;
            // A guess counts as a proper match once it was opened after typing this (see Usage.Searched).
            bool real = match >= Match.Proper || Usage.Searched(item.Id, typed);
            double use = Usage.You(item.Id, typed);
            hits.Add((new Found(item, match, use, real), match * (1 + use)));
        }
        return hits.OrderByDescending(h => h.Hit.Proper).ThenByDescending(h => h.Score).ThenBy(h => h.Hit.Item.Name.Length).Take(most).Select(h => h.Hit).ToList();
    }
}
