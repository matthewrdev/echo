using Echo.Models;
using System.Buffers;

namespace Echo.Tiling;

internal static class TileBudgetAllocator
{
    public static void Allocate(IReadOnlyList<TilePlan> tiles, int budget, int level)
    {
        if (budget < tiles.Count)
        {
            throw new EchoException($"LOD level {level} has {tiles.Count:N0} nonempty tiles but a scene-wide budget of only {budget:N0} triangles. Increase that level's budget or reduce subdivision depth.", 5);
        }

        var capacity = 0;
        foreach (var tile in tiles)
        {
            capacity = checked(capacity + tile.MaximumBudget);
        }

        var total = Math.Min(budget, capacity);
        var remaining = total - tiles.Count;
        var weight = capacity - tiles.Count;
        var allocated = 0;
        foreach (var tile in tiles)
        {
            var numerator = (long)remaining * (tile.MaximumBudget - 1);
            tile.TriangleBudget = 1 + (weight == 0 ? 0 : (int)(numerator / weight));
            tile.Remainder = weight == 0 ? 0 : numerator % weight;
            allocated += tile.TriangleBudget;
        }

        var spare = total - allocated;
        if (spare == 0)
        {
            return;
        }

        var ordered = ArrayPool<TilePlan>.Shared.Rent(tiles.Count);
        try
        {
            for (var index = 0; index < tiles.Count; index++)
            {
                ordered[index] = tiles[index];
            }

            ordered.AsSpan(0, tiles.Count).Sort((left, right) =>
            {
                var remainder = right.Remainder.CompareTo(left.Remainder);
                return remainder != 0 ? remainder : StringComparer.Ordinal.Compare(left.Id, right.Id);
            });
            for (var index = 0; index < spare; index++)
            {
                ordered[index].TriangleBudget++;
            }
        }
        finally
        {
            ArrayPool<TilePlan>.Shared.Return(ordered, clearArray: true);
        }
    }
}
