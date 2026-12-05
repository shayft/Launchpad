using Launchpad.Model;

namespace Launchpad.Search;

/// <summary>The Launchpad's own items for what was typed, for the Launchpad's search field and the search bar alike.</summary>
internal static class LocalSearch
{
    /// <summary>
    /// By name, full pinyin and initials, and by other names (see <see cref="OtherNames"/>), items inside
    /// folders included and hidden ones left out, best first by Match × (1 + You), the shorter name first
    /// when even. Proper matches come first, then the loose ones (letters in order, a slip), whatever the use:
    /// a guess never goes above something that really matches. <paramref name="folders"/> false leaves out
    /// the Launchpad's own folders.
    /// </summary>
    public static List<Item> Find(Board board, string text, int most, bool folders = true) => Find(board, text, most, out _, folders);

    /// <param name="proper">How many of the items returned, from the first, match properly; the rest are loose.</param>
    public static List<Item> Find(Board board, string text, int most, out int proper, bool folders = true)
    {
        HashSet<string> hidden = new(board.Layout.Hidden, StringComparer.OrdinalIgnoreCase);
        HashSet<string> placed = new(board.AllPlacedIds(), StringComparer.OrdinalIgnoreCase);
        List<(Item Item, bool Proper, double Score)> hits = new();
        foreach (Item item in board.Items.Values)
        {
            if (hidden.Contains(item.Id) || !placed.Contains(item.Id)) continue;
            if (!folders && item.Kind == ItemKind.Folder) continue;
            double match = OtherNames.Score(text, item);
            if (match <= 0) continue;
            hits.Add((item, match >= Match.Proper, match * (1 + Usage.You(item.Id, text))));
        }
        List<(Item Item, bool Proper, double Score)> best = hits.OrderByDescending(h => h.Proper).ThenByDescending(h => h.Score).ThenBy(h => h.Item.Name.Length).Take(most).ToList();
        proper = best.Count(h => h.Proper);
        return best.Select(h => h.Item).ToList();
    }
}
