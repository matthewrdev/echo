using Echo.Compute;
using Echo.Geometry;
using Echo.Models;
using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

internal static class TextureChartJointSolver
{
    public static TexturePatch? Join(TextureChartGeometry geometry, TexturePatch first, TexturePatch second,
        TextureLinearSystem scratch, bool compactAtlas, TextureChartDiagnostics diagnostics,
        CancellationToken cancellation, IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto)
    {
        cancellation.ThrowIfCancellationRequested();
        var firstKeys = Keys(first, 0, cancellation);
        var secondKeys = Keys(second, firstKeys.Count, cancellation);
        var sources = firstKeys.Keys.Select(first.SourceVertex).Concat(secondKeys.Keys.Select(second.SourceVertex)).ToArray();
        var groups = new TextureChartUnion(sources.Length);
        if (!JoinBoundary(geometry, first, second, firstKeys, secondKeys, groups, cancellation))
        {
            return null;
        }

        // Retain each input's UV identities, including its existing internal
        // cuts. Only endpoints on the shared boundary are identified. A raw
        // geometric weld here would close those cuts before the joint solve.
        var keys = new Dictionary<int, int>();
        var points = new List<V3>();
        var remappedSources = new List<int>();
        var triangles = new List<TextureChartTriangle>(first.Faces.Count + second.Faces.Count);
        Append(first, firstKeys, groups, sources, geometry, keys, points, remappedSources, triangles, cancellation);
        Append(second, secondKeys, groups, sources, geometry, keys, points, remappedSources, triangles, cancellation);
        var faces = first.Faces.Concat(second.Faces).ToList();
        var chart = new TextureChartMesh(points.ToArray(), triangles, remappedSources, faces.Sum(face => geometry.Areas[face]));
        var solution = TextureChartParameterizer.Solve(chart, cancellation, compute, backend,
            scratch, compactAtlas, diagnostics, "joint", harmonic: faces.Count <= 512);
        return solution.Accepted ? TextureChartPatch.Create(solution.Chart, faces, solution.Coordinates!) : null;
    }

    private static Dictionary<int, int> Keys(TexturePatch patch, int offset, CancellationToken cancellation)
    {
        var keys = new Dictionary<int, int>(patch.Coordinates.Count);
        foreach (var key in patch.Coordinates.Keys)
        {
            cancellation.ThrowIfCancellationRequested();
            keys.Add(key, offset + keys.Count);
        }

        return keys;
    }

    private static bool JoinBoundary(TextureChartGeometry geometry, TexturePatch first, TexturePatch second,
        IReadOnlyDictionary<int, int> firstKeys, IReadOnlyDictionary<int, int> secondKeys,
        TextureChartUnion groups, CancellationToken cancellation)
    {
        var lookup = new Dictionary<int, int>(second.Faces.Count);
        for (var face = 0; face < second.Faces.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            lookup.Add(second.Faces[face], face);
        }

        var joined = false;
        for (var face = 0; face < first.Faces.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var edge = 0; edge < 3; edge++)
            {
                var neighbour = geometry.Neighbours[first.Faces[face] * 3 + edge];
                if (!lookup.TryGetValue(neighbour, out var adjacent))
                {
                    continue;
                }

                for (var opposite = 0; opposite < 3; opposite++)
                {
                    if (geometry.Neighbours[neighbour * 3 + opposite] != first.Faces[face])
                    {
                        continue;
                    }

                    groups.Join(firstKeys[first.Triangles[face][edge]], secondKeys[second.Triangles[adjacent][(opposite + 1) % 3]]);
                    groups.Join(firstKeys[first.Triangles[face][(edge + 1) % 3]], secondKeys[second.Triangles[adjacent][opposite]]);
                    joined = true;
                    break;
                }
            }
        }

        return joined;
    }

    private static void Append(TexturePatch patch, IReadOnlyDictionary<int, int> inputKeys, TextureChartUnion groups,
        int[] sources, TextureChartGeometry geometry, Dictionary<int, int> keys, List<V3> points,
        List<int> remappedSources, List<TextureChartTriangle> triangles, CancellationToken cancellation)
    {
        foreach (var triangle in patch.Triangles)
        {
            cancellation.ThrowIfCancellationRequested();
            var remapped = new TextureChartTriangle();
            for (var corner = 0; corner < 3; corner++)
            {
                var root = groups.Find(inputKeys[triangle[corner]]);
                if (!keys.TryGetValue(root, out var key))
                {
                    key = keys.Count;
                    keys.Add(root, key);
                    remappedSources.Add(sources[root]);
                    points.Add(geometry.Points[sources[root]]);
                }

                remapped[corner] = key;
            }

            triangles.Add(remapped);
        }
    }
}
