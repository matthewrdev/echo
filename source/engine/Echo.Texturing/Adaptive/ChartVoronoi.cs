using Echo.Geometry;

namespace Echo.Texturing.Adaptive;

internal static class ChartVoronoi
{
    public static int[] Partition(ChartSurface surface, ChartCurvature curvature, CancellationToken cancellation)
    {
        var seeds = ChartSeeds.Select(surface, curvature.Mass, cancellation);
        var labels = new int[surface.Count];
        var distances = new double[surface.Count];
        var pending = new PriorityQueue<int, double>();
        for (var pass = 0; ; pass++)
        {
            Array.Fill(distances, double.PositiveInfinity);
            for (var region = 0; region < seeds.Length; region++)
            {
                var seed = seeds[region];
                labels[seed] = region;
                distances[seed] = 0;
                pending.Enqueue(seed, 0);
            }

            while (pending.TryDequeue(out var face, out var distance))
            {
                cancellation.ThrowIfCancellationRequested();
                if (distance > distances[face])
                {
                    continue;
                }

                for (var edge = face * 3; edge < face * 3 + 3; edge++)
                {
                    var other = surface.Neighbours[edge];
                    var candidate = distance + curvature.Distance[edge];
                    if (other >= 0 && candidate < distances[other])
                    {
                        labels[other] = labels[face];
                        distances[other] = candidate;
                        pending.Enqueue(other, candidate);
                    }
                }
            }

            if (pass == 4)
            {
                return labels;
            }

            seeds = Recenter(surface, curvature.Mass, seeds.Length, labels, distances);
        }
    }

    private static int[] Recenter(ChartSurface surface, double[] mass, int regions, int[] labels, double[] distances)
    {
        var centres = new V3[regions];
        var totals = new double[regions];
        var counts = new int[regions];
        var farthest = new int[regions];
        var nearest = new int[regions];
        Array.Fill(farthest, -1);
        for (var face = 0; face < labels.Length; face++)
        {
            var region = labels[face];
            centres[region] += surface.Centres[face] * mass[face];
            totals[region] += mass[face];
            counts[region]++;
            if (farthest[region] < 0 || distances[face] > distances[farthest[region]])
            {
                farthest[region] = face;
            }
        }

        for (var region = 0; region < regions; region++)
        {
            centres[region] /= totals[region];
        }

        var best = new double[regions];
        Array.Fill(best, double.PositiveInfinity);
        for (var face = 0; face < labels.Length; face++)
        {
            var region = labels[face];
            var delta = surface.Centres[face] - centres[region];
            var squared = delta.Dot(delta);
            if (squared < best[region])
            {
                nearest[region] = face;
                best[region] = squared;
            }
        }

        var seeds = new SortedSet<int>(nearest);
        for (var region = 0; region < regions; region++)
        {
            if (counts[region] > 2350)
            {
                seeds.Add(farthest[region]);
            }
        }

        return seeds.ToArray();
    }
}
