using Echo.Geometry;
using Echo.Storage.Resources;

namespace Echo.Simplification;

internal static class CollapsePartitions
{
    // Keep cuts independent of worker count and device memory. Large scans
    // need more schedulable regions without multiplying seams on small meshes.
    internal static int RegionCount(int faces)
    {
        var capacity = Math.Clamp(faces / 1048576, 16, 64);
        return Math.Min(capacity, faces / 262144);
    }

    // Sample in input order so worker count and paging cannot change the cuts.
    // A concentrated scan can have long empty tails on its longest axis.
    public static int Plan(IList<V3> positions, int longest, ReadOnlySpan<double> minimum,
        ReadOnlySpan<double> maximum, Span<double> cuts, CancellationToken cancellation)
    {
        var regions = cuts.Length - 1;
        var extent = maximum[longest] - minimum[longest];
        for (var i = 0; i <= regions; i++)
        {
            cuts[i] = minimum[longest] + extent * i / regions;
        }

        if (positions.Count < regions * 256L)
        {
            return longest;
        }

        using var samples = new PooledBuffer<V3>(Math.Min(65536, positions.Count));
        using var values = new PooledBuffer<double>(samples.Count);
        using var counts = new PooledBuffer<int>(regions, 0);
        for (var i = 0; i < samples.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var point = positions[(int)((long)i * positions.Count / samples.Count)];
            samples[i] = point;
            var relative = (Coordinate(point, longest) - minimum[longest]) / extent;
            counts[Math.Clamp((int)(relative * regions), 0, regions - 1)]++;
        }

        // Retain uniform cuts when no slab exceeds 1.5 times the mean.
        var largest = 0;
        foreach (var count in counts.Span)
        {
            largest = Math.Max(largest, count);
        }

        if (2L * largest * regions <= 3L * samples.Count)
        {
            return longest;
        }

        var selected = longest;
        var best = double.PositiveInfinity;
        using var candidate = new PooledBuffer<double>(cuts.Length);
        for (var axis = 0; axis < 3; axis++)
        {
            if (maximum[axis] <= minimum[axis])
            {
                continue;
            }

            for (var i = 0; i < samples.Count; i++)
            {
                values[i] = Coordinate(samples[i], axis);
            }

            values.Span.Sort();
            candidate[0] = minimum[axis];
            candidate[regions] = maximum[axis];
            for (var i = 1; i < regions; i++)
            {
                var index = (int)((long)i * samples.Count / regions);
                candidate[i] = values[index - 1] + (values[index] - values[index - 1]) * .5;
            }

            // Equal populations in thin slabs imply more geometry near each
            // seam. Prefer wider slabs and reject coincident quantiles.
            var score = 0d;
            for (var i = 0; i < regions; i++)
            {
                var width = candidate[i + 1] - candidate[i];
                if (width <= 0)
                {
                    score = double.PositiveInfinity;
                    break;
                }

                score += 1 / width;
            }

            if (score < best)
            {
                best = score;
                selected = axis;
                candidate.Span.CopyTo(cuts);
            }
        }

        return selected;
    }

    private static double Coordinate(V3 point, int axis) => axis == 0 ? point.X : axis == 1 ? point.Y : point.Z;
}
