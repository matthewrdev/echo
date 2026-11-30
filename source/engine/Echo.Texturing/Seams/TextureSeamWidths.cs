using Echo.Geometry;
using Echo.Models;

namespace Echo.Texturing.Seams;

internal static class TextureSeamWidths
{
    public static double[] Measure(Surface mesh, IList<double[]> uvs, SurfaceTopology topology, int size,
        CancellationToken cancellation)
    {
        var parents = Enumerable.Range(0, mesh.Faces.Count).ToArray();
        var joined = new bool[mesh.Faces.Count * 3];
        for (var face = 0; face < mesh.Faces.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var vertices = mesh.Faces[face];
            for (var edge = 0; edge < 3; edge++)
            {
                var other = topology.Neighbours[face * 3 + edge];
                if (other < 0)
                {
                    continue;
                }

                var a = vertices[edge];
                var b = vertices[(edge + 1) % 3];
                var adjacent = mesh.Faces[other];
                var oa = Array.FindIndex(adjacent, vertex => topology.WeldedVertices[vertex] == topology.WeldedVertices[a]);
                var ob = Array.FindIndex(adjacent, vertex => topology.WeldedVertices[vertex] == topology.WeldedVertices[b]);
                var sameChart = oa >= 0 && ob >= 0
                    && Distance(uvs[a], uvs[adjacent[oa]]) * size < 1e-4
                    && Distance(uvs[b], uvs[adjacent[ob]]) * size < 1e-4;
                if (sameChart)
                {
                    joined[face * 3 + edge] = true;
                    parents[Root(parents, other)] = Root(parents, face);
                }
            }
        }

        var areas = new double[parents.Length];
        var perimeters = new double[parents.Length];
        for (var face = 0; face < mesh.Faces.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var root = Root(parents, face);
            var vertices = mesh.Faces[face];
            var a = uvs[vertices[0]];
            var b = uvs[vertices[1]];
            var c = uvs[vertices[2]];
            areas[root] += Math.Abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])) * .5 * size * size;
            for (var edge = 0; edge < 3; edge++)
            {
                if (!joined[face * 3 + edge])
                {
                    perimeters[root] += Distance(uvs[vertices[edge]], uvs[vertices[(edge + 1) % 3]]) * size;
                }
            }
        }

        var widths = new double[parents.Length];
        for (var face = 0; face < parents.Length; face++)
        {
            var root = Root(parents, face);
            // Area/perimeter limits the strip on both tiny and elongated islands.
            // A square island permits at most one eighth of its side length.
            widths[face] = perimeters[root] > 0 ? areas[root] / (2 * perimeters[root]) : 0;
        }

        return widths;
    }

    private static int Root(int[] parents, int index)
    {
        while (parents[index] != index)
        {
            parents[index] = parents[parents[index]];
            index = parents[index];
        }

        return index;
    }

    private static double Distance(double[] a, double[] b) => Math.Sqrt(Math.Pow(a[0] - b[0], 2) + Math.Pow(a[1] - b[1], 2));
}
