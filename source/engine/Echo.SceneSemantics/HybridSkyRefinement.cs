using SkiaSharp;

namespace Echo.SceneSemantics;

/// <summary>Keep fixed-grid inference where an image-guided sky mask lacks independent tile support.</summary>
public static class HybridSkyRefinement
{
    public static IReadOnlyList<SemanticTileOrigin> Plan(SemanticProbabilityPlanes context,
        ReadOnlySpan<SKColor> pixels, int cellSize, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (cellSize <= 0 || SemanticTileConstants.Alignment % cellSize != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize));
        }

        if (pixels.Length != checked(context.Width * context.Height * cellSize * cellSize))
        {
            throw new ArgumentException("Expected one colour per resized image pixel.", nameof(pixels));
        }

        var columns = SemanticTileLayout.Origins(context.Width * cellSize);
        var rows = SemanticTileLayout.Origins(context.Height * cellSize);
        var edge = SemanticTileConstants.TileSize / cellSize;
        var tiles = new List<SemanticTileOrigin>();
        foreach (var top in rows)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var left in columns)
            {
                if (SemanticRefinement.NeedsTile(context, left / cellSize, top / cellSize, edge, false))
                {
                    tiles.Add(new SemanticTileOrigin(left, top));
                }
            }
        }

        if (tiles.Count == 0)
        {
            return tiles;
        }

        var priority = SkyBoundaryGuidance.Apply(context, pixels, cellSize, cancellation);
        var coverage = new float[priority.Length];
        foreach (var tile in tiles)
        {
            Visit(tile, 1);
        }

        // Allow at most 1/64 of a tile's area in unsupported uncertainty per removal.
        // Re-evaluate neighbours after removing a tile so two overlapping tiles cannot
        // each rely on the other to cover the same boundary.
        var budget = edge * edge / 64f;
        var costs = tiles.Select(tile => Visit(tile, 0)).ToList();
        while (tiles.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var least = costs.Min();
            if (least > budget)
            {
                break;
            }

            var index = costs.IndexOf(least);
            var removed = tiles[index];
            tiles.RemoveAt(index);
            costs.RemoveAt(index);
            Visit(removed, -1);
            for (var i = 0; i < tiles.Count; i++)
            {
                var neighbour = tiles[i];
                var dx = Math.Abs(neighbour.Left - removed.Left);
                var dy = Math.Abs(neighbour.Top - removed.Top);
                if (dx < SemanticTileConstants.TileSize && dy < SemanticTileConstants.TileSize)
                {
                    costs[i] = Visit(neighbour, 0);
                }
            }
        }

        return tiles;

        float Visit(SemanticTileOrigin tile, int change)
        {
            cancellation.ThrowIfCancellationRequested();
            var left = tile.Left / cellSize;
            var top = tile.Top / cellSize;
            var cost = 0f;
            for (var y = 0; y < edge; y++)
            {
                var row = (top + y) * context.Width + left;
                var vertical = SemanticTileLayout.EdgeWeight(y, edge, top == 0, top + edge == context.Height);
                for (var x = 0; x < edge; x++)
                {
                    var horizontal = SemanticTileLayout.EdgeWeight(x, edge, left == 0, left + edge == context.Width);
                    var weight = horizontal * vertical;
                    if (change != 0)
                    {
                        coverage[row + x] += change * weight;
                    }
                    else if (coverage[row + x] - weight < .5f)
                    {
                        cost += priority[row + x];
                    }
                }
            }

            return cost;
        }
    }
}
