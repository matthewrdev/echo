using Echo.Models;

namespace Echo.Tiling;

internal static class TileBudgetAllocator
{
    public static void Allocate(IReadOnlyList<TilePlan> tiles, int budget, int level)
    {
        if (budget < tiles.Count)
        {
            throw new EchoException($"LOD level {level} has {tiles.Count:N0} nonempty tiles but a scene-wide budget of only {budget:N0} triangles. Increase that level's budget or reduce subdivision depth.", 5);
        }

        var capacity = tiles.Sum(tile => tile.MaximumBudget);
        var total = Math.Min(budget, capacity);
        var remaining = total - tiles.Count;
        var weight = capacity - tiles.Count;
        foreach (var tile in tiles)
        {
            var numerator = (long)remaining * (tile.MaximumBudget - 1);
            tile.TriangleBudget = 1 + (weight == 0 ? 0 : (int)(numerator / weight));
            tile.Remainder = weight == 0 ? 0 : numerator % weight;
        }

        var spare = total - tiles.Sum(tile => tile.TriangleBudget);
        foreach (var tile in tiles.OrderByDescending(tile => tile.Remainder).ThenBy(tile => tile.Id, StringComparer.Ordinal).Take(spare))
        {
            tile.TriangleBudget++;
        }
    }
}
