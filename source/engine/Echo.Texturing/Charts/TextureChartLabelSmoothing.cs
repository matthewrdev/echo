namespace Echo.Texturing.Charts;

/// <summary>
/// Absorbs connected chart-group regions that are too small to justify their own
/// UV island into the neighbouring group. Per-face vegetation and inferred-colour
/// labels are speckled; used directly as chart boundaries they create thousands
/// of islands whose gutters cost more atlas space than their texels. Painted
/// priority bands are never crossed, and colour provenance is not changed.
/// </summary>
internal static class TextureChartLabelSmoothing
{
    /// <summary>
    /// Estimates the world area of a chart 32 final-atlas texels wide from the
    /// photographed surface area that the atlas must hold at full density.
    /// </summary>
    public static double MinimumArea(TextureChartGeometry geometry, IReadOnlyList<int> groups, int atlasSize)
    {
        const double minimumChartTexels = 32;
        const double expectedAtlasFill = .5;
        const int inferredBit = 1;
        var photographedArea = 0d;
        var totalArea = 0d;
        for (var face = 0; face < groups.Count; face++)
        {
            var area = geometry.Areas[face];
            totalArea += area;
            if ((groups[face] & inferredBit) == 0)
            {
                photographedArea += area;
            }
        }

        var fullDensityArea = photographedArea > 0 ? photographedArea : totalArea;
        if (fullDensityArea <= 0 || atlasSize <= 0)
        {
            return 0;
        }

        var texelsPerUnit = Math.Sqrt(expectedAtlasFill * atlasSize * (double)atlasSize / fullDensityArea);
        var side = minimumChartTexels / texelsPerUnit;
        return side * side;
    }

    /// <summary>Relabels small regions in place and returns the number of faces that changed group.</summary>
    public static int Smooth(TextureChartGeometry geometry, int[] groups, double minimumArea,
        CancellationToken cancellation)
    {
        const int passes = 4;
        if (groups.Length != geometry.Surface.Faces.Count)
        {
            throw new ArgumentException("Expected one chart group per surface face.", nameof(groups));
        }

        if (!double.IsFinite(minimumArea) || minimumArea <= 0)
        {
            return 0;
        }

        var absorbed = 0;
        var region = new int[groups.Length];
        var order = new int[groups.Length];
        var neighbours = new Dictionary<int, int>();
        for (var pass = 0; pass < passes; pass++)
        {
            var starts = new List<int>();
            var areas = new List<double>();
            Label(geometry, groups, region, order, starts, areas, cancellation);
            var small = Enumerable.Range(0, areas.Count)
                .Where(index => areas[index] < minimumArea)
                .OrderBy(index => areas[index])
                .ThenBy(index => order[starts[index]])
                .ToArray();
            var changed = 0;
            foreach (var index in small)
            {
                cancellation.ThrowIfCancellationRequested();
                var start = starts[index];
                var end = index + 1 < starts.Count ? starts[index + 1] : order.Length;
                var target = DominantNeighbour(geometry, groups, order, start, end, neighbours);
                if (target == null)
                {
                    continue;
                }

                for (var entry = start; entry < end; entry++)
                {
                    groups[order[entry]] = target.Value;
                }

                changed += end - start;
            }

            absorbed += changed;
            if (changed == 0)
            {
                break;
            }
        }

        return absorbed;
    }

    private static void Label(TextureChartGeometry geometry, int[] groups, int[] region, int[] order,
        List<int> starts, List<double> areas, CancellationToken cancellation)
    {
        Array.Fill(region, -1);
        var written = 0;
        for (var seed = 0; seed < groups.Length; seed++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (region[seed] >= 0)
            {
                continue;
            }

            var id = starts.Count;
            var start = written;
            var area = 0d;
            starts.Add(start);
            region[seed] = id;
            order[written++] = seed;
            for (var cursor = start; cursor < written; cursor++)
            {
                var face = order[cursor];
                area += geometry.Areas[face];
                for (var edge = 0; edge < 3; edge++)
                {
                    var adjacent = geometry.Neighbours[face * 3 + edge];
                    var joins = adjacent >= 0 && region[adjacent] < 0 && groups[adjacent] == groups[face];
                    if (joins)
                    {
                        region[adjacent] = id;
                        order[written++] = adjacent;
                    }
                }
            }

            areas.Add(area);
        }
    }

    private static int? DominantNeighbour(TextureChartGeometry geometry, int[] groups, int[] order,
        int start, int end, Dictionary<int, int> neighbours)
    {
        neighbours.Clear();
        var current = groups[order[start]];
        for (var entry = start; entry < end; entry++)
        {
            var face = order[entry];
            for (var edge = 0; edge < 3; edge++)
            {
                var adjacent = geometry.Neighbours[face * 3 + edge];
                if (adjacent < 0)
                {
                    continue;
                }

                var group = groups[adjacent];
                var compatible = group != current && Band(group) == Band(current);
                if (compatible)
                {
                    neighbours[group] = neighbours.GetValueOrDefault(group) + 1;
                }
            }
        }

        int? best = null;
        var bestEdges = 0;
        foreach (var (group, edges) in neighbours)
        {
            var better = edges > bestEdges || (edges == bestEdges && group < best);
            if (better)
            {
                best = group;
                bestEdges = edges;
            }
        }

        return best;
    }

    // Groups encode priority band * 4 plus vegetation and inferred bits; an
    // arithmetic shift floors negative bands as well.
    private static int Band(int group) => group >> 2;
}
