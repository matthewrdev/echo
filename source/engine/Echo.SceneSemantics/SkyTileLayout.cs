namespace Echo.SceneSemantics;

/// <summary>Cover the sky boundary in each column without refining empty rows twice.</summary>
public static class SkyTileLayout
{
    public static IReadOnlyList<SemanticTileOrigin> Plan(SemanticProbabilityPlanes coarse, int cellSize,
        CancellationToken cancellation)
    {
        if (cellSize <= 0 || SemanticTileConstants.Alignment % cellSize != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize));
        }

        const int tileSize = SemanticTileConstants.TileSize;
        var width = checked(coarse.Width * cellSize);
        var columns = SemanticTileLayout.Origins(width);
        var rows = SemanticTileLayout.Origins(checked(coarse.Height * cellSize));
        var best = Cover(columns);

        // The last two fixed-grid columns can overlap most of a tile. Spread
        // the columns evenly only when doing so eliminates a whole inference.
        // Keep at least two output cells of overlap. The existing feather
        // retains the context prediction where the combined weight is low.
        const int maximumStride = tileSize - 2 * SemanticTileConstants.Alignment;
        var extent = width - tileSize;
        var intervals = (extent + maximumStride - 1) / maximumStride;
        if (intervals > 0 && intervals + 1 < columns.Count)
        {
            var compact = new int[intervals + 1];
            for (var index = 0; index <= intervals; index++)
            {
                compact[index] = (int)Math.Round((double)extent / SemanticTileConstants.Alignment * index / intervals)
                    * SemanticTileConstants.Alignment;
            }

            var candidate = Cover(compact);
            if (candidate.Count < best.Count)
            {
                best = candidate;
            }
        }

        return best.OrderBy(tile => tile.Top).ThenBy(tile => tile.Left).ToArray();

        List<SemanticTileOrigin> Cover(IReadOnlyList<int> origins)
        {
            var tiles = new List<SemanticTileOrigin>();
            var required = new bool[coarse.Height];
            var edge = tileSize / cellSize;
            var original = new List<int>();
            var shifted = new List<int>();
            foreach (var left in origins)
            {
                cancellation.ThrowIfCancellationRequested();
                original.Clear();
                foreach (var top in rows)
                {
                    if (SemanticRefinement.NeedsTile(coarse, left / cellSize, top / cellSize, edge, false))
                    {
                        original.Add(top);
                    }
                }

                var selected = original;
                if (original.Count > 1)
                {
                    SemanticRefinement.MarkSkyRows(coarse, left / cellSize, edge, required);
                    shifted.Clear();
                    CoverRows(required, cellSize, rows, shifted);
                    if (shifted.Count < original.Count)
                    {
                        selected = shifted;
                    }
                }

                foreach (var top in selected)
                {
                    tiles.Add(new SemanticTileOrigin(left, top));
                }
            }

            return tiles;
        }
    }

    private static void CoverRows(bool[] required, int cellSize, IReadOnlyList<int> rows, List<int> output)
    {
        const int edge = SemanticTileConstants.TileSize;
        const int alignment = SemanticTileConstants.Alignment;
        const int margin = (edge - SemanticTileConstants.TileStride) / 2;
        var height = required.Length * cellSize;
        var next = 0;
        while (next < required.Length)
        {
            var first = Array.IndexOf(required, true, next);
            if (first < 0)
            {
                return;
            }

            // Greedily cover as far as possible while retaining the feather
            // on both sides. Prefer an existing tile if it covers the same rows.
            var latest = Math.Clamp((first * cellSize - margin) / alignment * alignment, 0, height - edge);
            next = latest == height - edge ? required.Length : (latest + edge - margin) / cellSize;
            var last = Array.LastIndexOf(required, true, next - 1, next - first);
            var earliest = Math.Min(height, (last + 1) * cellSize + margin) - edge;
            var top = rows.FirstOrDefault(row => row >= earliest && row <= latest, latest);
            output.Add(top);
        }
    }
}
