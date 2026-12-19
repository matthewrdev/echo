using Echo.Export;
using Echo.Geometry;
using Echo.Models;

namespace Echo.Pipeline.Exporting;

internal static class MeshIslandFilter
{
    public static TexturedGlb Apply(TexturedGlb source, double ratio, CancellationToken cancellation)
    {
        if (!(ratio > 0 && ratio <= 1))
        {
            throw new EchoException("--min-island-ratio must be greater than zero and at most one.", 2);
        }

        // Count faces joined by position, including vertices split at UV seams.
        // Negative roots store component sizes. The output keeps original UV indices separate.
        var mesh = source.Mesh;
        var parents = new int[mesh.Faces.Count];
        Array.Fill(parents, -1);
        var owners = new Dictionary<V3, int>();
        for (var i = 0; i < mesh.Faces.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var vertex in mesh.Faces[i])
            {
                var point = new V3(mesh.Vertices[vertex]);
                if (!owners.TryAdd(point, i))
                {
                    Union(parents, i, owners[point]);
                }
            }
        }

        var threshold = Math.Max(1, (int)(-parents.Min() * ratio));
        var result = new Surface();
        var uvs = new List<double[]>();
        var indices = new int[mesh.Vertices.Count];
        Array.Fill(indices, -1);
        for (var i = 0; i < mesh.Faces.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (-parents[Root(parents, i)] < threshold)
            {
                continue;
            }

            var face = (int[])mesh.Faces[i].Clone();
            for (var j = 0; j < face.Length; j++)
            {
                var vertex = face[j];
                if (indices[vertex] < 0)
                {
                    indices[vertex] = result.Vertices.Count;
                    result.Vertices.Add(mesh.Vertices[vertex]);
                    uvs.Add(source.Uvs[vertex]);
                }

                face[j] = indices[vertex];
            }

            result.Faces.Add(face);
        }

        return new TexturedGlb(result, uvs, source.Atlas);
    }

    private static int Root(int[] parents, int index)
    {
        while (parents[index] >= 0)
        {
            index = parents[index];
        }

        return index;
    }

    private static void Union(int[] parents, int a, int b)
    {
        a = Root(parents, a);
        b = Root(parents, b);
        if (a == b)
        {
            return;
        }

        if (parents[a] > parents[b])
        {
            (a, b) = (b, a);
        }

        parents[a] += parents[b];
        parents[b] = a;
    }
}
