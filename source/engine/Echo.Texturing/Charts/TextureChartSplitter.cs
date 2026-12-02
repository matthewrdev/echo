namespace Echo.Texturing.Charts;

internal static class TextureChartSplitter
{
    public static List<List<int>> Split(TextureChartGeometry geometry, TextureChartMesh chart,
        List<int> faces, double[]? coordinates, CancellationToken cancellation)
    {
        var local = new Dictionary<int, int>(faces.Count);
        for (var index = 0; index < faces.Count; index++)
        {
            local.Add(faces[index], index);
        }

        var scores = TextureChartDistortion.Measure(chart, coordinates, cancellation);
        var first = Enumerable.Range(0, faces.Count).MaxBy(index => scores[index]);
        var defect = DefectSeeds(geometry, faces, local, scores, first, cancellation);
        IReadOnlyList<int> seeds = defect ?? [first];
        var distances = Enumerable.Repeat(-1, faces.Count).ToArray();
        var queue = new Queue<int>();
        foreach (var seed in seeds)
        {
            queue.Enqueue(seed);
            distances[seed] = 0;
        }
        var second = first;
        while (queue.TryDequeue(out var index))
        {
            cancellation.ThrowIfCancellationRequested();
            second = index;
            for (var edge = 0; edge < 3; edge++)
            {
                var adjacent = geometry.Neighbours[faces[index] * 3 + edge];
                if (local.TryGetValue(adjacent, out var other) && distances[other] < 0)
                {
                    distances[other] = distances[index] + 1;
                    queue.Enqueue(other);
                }
            }
        }

        if (first == second || distances.Any(distance => distance < 0))
        {
            return TextureChartRegions.ConnectedParts(geometry, faces, cancellation);
        }

        // Both fronts grow only through faces they own. Every child stays connected;
        // disconnected scraps are never manufactured by subtracting a half-region.
        var owner = Enumerable.Repeat(-1, faces.Count).ToArray();
        var costs = Enumerable.Repeat(double.PositiveInfinity, faces.Count * 2).ToArray();
        var pending = new PriorityQueue<int, double>();
        foreach (var seed in seeds)
        {
            pending.Enqueue(seed * 2, 0);
            costs[seed * 2] = 0;
        }

        pending.Enqueue(second * 2 + 1, 0);
        costs[second * 2 + 1] = 0;
        List<List<int>> result = [[], []];
        while (pending.TryDequeue(out var entry, out var cost))
        {
            cancellation.ThrowIfCancellationRequested();
            var index = entry / 2;
            var side = entry % 2;
            if (owner[index] >= 0 || cost != costs[entry])
            {
                continue;
            }

            owner[index] = side;
            result[side].Add(faces[index]);
            for (var edge = 0; edge < 3; edge++)
            {
                var adjacent = geometry.Neighbours[faces[index] * 3 + edge];
                if (!local.TryGetValue(adjacent, out var other) || owner[other] >= 0)
                {
                    continue;
                }

                var defective = scores[other] > 1;
                var penalty = defect == null ? 1d : side == 0 ? defective ? 1d : 2d : defective ? 4d : 1d;
                var next = other * 2 + side;
                var candidate = cost + penalty;
                if (candidate < costs[next])
                {
                    costs[next] = candidate;
                    pending.Enqueue(next, candidate);
                }
            }
        }

        return result;
    }

    private static IReadOnlyList<int>? DefectSeeds(TextureChartGeometry geometry, IReadOnlyList<int> faces,
        IReadOnlyDictionary<int, int> local, IReadOnlyList<double> scores, int first, CancellationToken cancellation)
    {
        if (scores[first] <= 1)
        {
            return null;
        }

        var defect = new HashSet<int> { first };
        var pending = new Queue<int>();
        pending.Enqueue(first);
        while (pending.TryDequeue(out var index))
        {
            cancellation.ThrowIfCancellationRequested();
            for (var edge = 0; edge < 3; edge++)
            {
                var adjacent = geometry.Neighbours[faces[index] * 3 + edge];
                if (!local.TryGetValue(adjacent, out var other) || scores[other] <= 1)
                {
                    continue;
                }

                if (defect.Add(other))
                {
                    if (defect.Count > faces.Count / 4)
                    {
                        return null;
                    }

                    pending.Enqueue(other);
                }
            }
        }

        // Keep a localized defect connected as one seed region. A broad failure
        // still uses two competing fronts so recursion can make progress.
        return defect.Order().ToArray();
    }

}
