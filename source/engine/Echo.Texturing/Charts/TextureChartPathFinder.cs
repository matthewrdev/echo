namespace Echo.Texturing.Charts;

internal static class TextureChartPathFinder
{
    public static TextureChartPaths Find(TextureChartMesh chart, IEnumerable<int> roots, CancellationToken cancellation,
        TextureChartGraph? graph = null)
    {
        graph ??= new TextureChartGraph(chart, cancellation);

        var distances = Enumerable.Repeat(double.PositiveInfinity, chart.Points.Length).ToArray();
        var parents = Enumerable.Repeat(-1, chart.Points.Length).ToArray();
        var pending = new PriorityQueue<int, double>();
        foreach (var root in roots)
        {
            distances[root] = 0;
            pending.Enqueue(root, 0);
        }

        while (pending.TryDequeue(out var vertex, out var distance))
        {
            cancellation.ThrowIfCancellationRequested();
            if (distance != distances[vertex])
            {
                continue;
            }

            for (var edge = graph.Offsets[vertex]; edge < graph.Offsets[vertex + 1]; edge++)
            {
                var other = graph.Neighbours[edge];
                var candidate = distance + graph.Lengths[edge];
                if (candidate < distances[other])
                {
                    distances[other] = candidate;
                    parents[other] = vertex;
                    pending.Enqueue(other, candidate);
                }
            }
        }

        return new TextureChartPaths(parents, distances);
    }
}
