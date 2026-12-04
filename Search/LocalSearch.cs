using Launchpad.Model;

namespace Launchpad.Search;

/// <summary>The Launchpad's own items for what was typed, for the Launchpad's search field and the search bar alike.</summary>
internal static class LocalSearch
{
    /// <summary>
    /// By name, full pinyin and initials, items inside folders included and hidden ones left out, best
    /// first by Match × (1 + You), the shorter name first when even. <paramref name="folders"/> false
    /// leaves out the Launchpad's own folders.
    /// </summary>
    public static List<Item> Find(Board board, string text, int most, bool folders = true)
    {
        HashSet<string> hidden = new(board.Layout.Hidden, StringComparer.OrdinalIgnoreCase);
        HashSet<string> placed = new(board.AllPlacedIds(), StringComparer.OrdinalIgnoreCase);
        List<(Item Item, double Score)> hits = new();
        foreach (Item item in board.Items.Values)
        {
            if (hidden.Contains(item.Id) || !placed.Contains(item.Id)) continue;
            if (!folders && item.Kind == ItemKind.Folder) continue;
            double match = Match.Score(text, item.Key);
            if (match <= 0) continue;
            hits.Add((item, match * (1 + Usage.You(item.Id, text))));
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Item.Name.Length).Take(most).Select(h => h.Item).ToList();
    }
}
