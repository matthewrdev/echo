namespace Echo.Texturing.Charts;

// Compact chart-local adjacency reused by the two geodesic pin searches.
internal sealed class TextureChartGraph
{
    public TextureChartGraph(TextureChartMesh chart, CancellationToken cancellation)
    {
        Offsets = new int[chart.Points.Length + 1];
        foreach (var triangle in chart.Triangles)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var corner = 0; corner < 3; corner++)
            {
                Offsets[triangle[corner] + 1] += 2;
            }
        }

        for (var vertex = 1; vertex < Offsets.Length; vertex++)
        {
            Offsets[vertex] += Offsets[vertex - 1];
        }

        Neighbours = new int[Offsets[^1]];
        Lengths = new double[Offsets[^1]];
        var next = (int[])Offsets.Clone();
        foreach (var triangle in chart.Triangles)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var corner = 0; corner < 3; corner++)
            {
                var first = triangle[corner];
                var second = triangle[(corner + 1) % 3];
                var length = (chart.Points[first] - chart.Points[second]).Length;
                var forward = next[first]++;
                var reverse = next[second]++;
                Neighbours[forward] = second;
                Neighbours[reverse] = first;
                Lengths[forward] = length;
                Lengths[reverse] = length;
            }
        }
    }

    public int[] Offsets
    {
        get;
    }
    public int[] Neighbours
    {
        get;
    }
    public double[] Lengths
    {
        get;
    }
}
