using Echo.Geometry;
using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

internal static class TextureChartStitcher
{
    public static TexturePatch? Join(TextureChartGeometry geometry, TexturePatch first, TexturePatch second,
        CancellationToken cancellation, bool compactAtlas, TextureChartDiagnostics? diagnostics, string phase, TextureChartMergeWorkspace? workspace = null)
    {
        cancellation.ThrowIfCancellationRequested();
        workspace ??= new TextureChartMergeWorkspace();
        var firstIndex = workspace.Index(geometry, first);
        var secondIndex = workspace.Index(geometry, second);
        var firstKeys = firstIndex.Keys;
        var secondKeys = secondIndex.Keys;
        var seams = Seams(geometry, first, second, firstIndex, secondIndex, cancellation);
        var vertexCount = firstKeys.Count + secondKeys.Count;
        workspace.Prepare(vertexCount, first, second);
        if (seams.Count == 0)
        {
            return null;
        }

        Copy(first, firstKeys, 0);
        Copy(second, secondKeys, firstKeys.Count);
        var sources = workspace.Sources;
        var points = workspace.Points;
        var original = workspace.Original;
        var triangles = workspace.Triangles;
        var faces = workspace.Faces;
        var area = faces.Sum(face => geometry.Areas[face]);
        var aligned = workspace.Aligned;

        void Copy(TexturePatch patch, IReadOnlyDictionary<int, int> keys, int offset)
        {
            foreach (var entry in keys)
            {
                var index = offset + entry.Value;
                var source = patch.SourceVertex(entry.Key);
                workspace.Sources[index] = source;
                workspace.Points[index] = geometry.Points[source];
                var coordinate = patch.Coordinates[entry.Key];
                workspace.Original[index * 2] = coordinate[0];
                workspace.Original[index * 2 + 1] = coordinate[1];
            }

            foreach (var triangle in patch.Triangles)
            {
                workspace.Triangles.Add(new TextureChartTriangle(offset + keys[triangle[0]],
                    offset + keys[triangle[1]], offset + keys[triangle[2]]));
            }
        }

        foreach (var seam in seams.OrderByDescending(seam => seam.Length).ThenBy(seam => seam.FirstA)
            .ThenBy(seam => seam.SecondA).Take(3))
        {
            cancellation.ThrowIfCancellationRequested();
            var coordinates = Align(original, aligned, firstKeys.Count, vertexCount, seam);
            if (coordinates == null)
            {
                continue;
            }

            var joined = Weld(points, sources, triangles, coordinates, seams, area, seam.Length * 1e-8, cancellation);
            if (TextureChartValidation.Accept(joined.Chart, joined.Coordinates, cancellation, compactAtlas,
                diagnostics, phase, "stitch"))
            {
                return TextureChartPatch.Create(joined.Chart, faces, joined.Coordinates!);
            }
        }

        return null;
    }

    private static List<TextureChartSeam> Seams(TextureChartGeometry geometry, TexturePatch first, TexturePatch second,
        TextureChartPatchIndex firstIndex, TextureChartPatchIndex secondIndex, CancellationToken cancellation)
    {
        var firstKeys = firstIndex.Keys;
        var secondKeys = secondIndex.Keys;
        var lookup = secondIndex.Faces;
        var seams = new List<TextureChartSeam>();
        foreach (var corner in firstIndex.BoundaryCorners)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = corner / 3;
            var edge = corner % 3;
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

                var a = first.Triangles[face][edge];
                var b = first.Triangles[face][(edge + 1) % 3];
                var c = second.Triangles[adjacent][(opposite + 1) % 3];
                var d = second.Triangles[adjacent][opposite];
                var length = (geometry.Points[first.SourceVertex(a)] - geometry.Points[first.SourceVertex(b)]).Length;
                seams.Add(new TextureChartSeam(firstKeys[a], firstKeys[b], firstKeys.Count + secondKeys[c], firstKeys.Count + secondKeys[d], length));
                break;
            }
        }

        return seams;
    }

    private static double[]? Align(double[] original, double[] coordinates, int firstVertices, int vertexCount, TextureChartSeam seam)
    {
        var ax = original[seam.FirstB * 2] - original[seam.FirstA * 2];
        var ay = original[seam.FirstB * 2 + 1] - original[seam.FirstA * 2 + 1];
        var bx = original[seam.SecondB * 2] - original[seam.SecondA * 2];
        var by = original[seam.SecondB * 2 + 1] - original[seam.SecondA * 2 + 1];
        var length = bx * bx + by * by;
        var real = (ax * bx + ay * by) / length;
        var imaginary = (ay * bx - ax * by) / length;
        var scaleSquared = real * real + imaginary * imaginary;
        if (!double.IsFinite(scaleSquared) || scaleSquared < .25 || scaleSquared > 4)
        {
            return null;
        }

        // A similarity transform preserves each island's angles and existing
        // cuts. The full joined map still has to pass the normal stretch gates.
        original.AsSpan(0, vertexCount * 2).CopyTo(coordinates);
        for (var vertex = firstVertices; vertex < vertexCount; vertex++)
        {
            var x = original[vertex * 2] - original[seam.SecondA * 2];
            var y = original[vertex * 2 + 1] - original[seam.SecondA * 2 + 1];
            coordinates[vertex * 2] = original[seam.FirstA * 2] + real * x - imaginary * y;
            coordinates[vertex * 2 + 1] = original[seam.FirstA * 2 + 1] + imaginary * x + real * y;
        }

        return coordinates;
    }

    private static TextureChartParameterization Weld(V3[] points, int[] sources, List<TextureChartTriangle> triangles,
        double[] coordinates, IReadOnlyList<TextureChartSeam> seams, double area, double tolerance, CancellationToken cancellation)
    {
        var groups = new TextureChartUnion(points.Length);
        foreach (var seam in seams)
        {
            var matches = Near(coordinates, seam.FirstA, seam.SecondA, tolerance)
                && Near(coordinates, seam.FirstB, seam.SecondB, tolerance);
            if (matches)
            {
                groups.Join(seam.FirstA, seam.SecondA);
                groups.Join(seam.FirstB, seam.SecondB);
            }
        }

        var keys = new Dictionary<int, int>();
        var joinedPoints = new List<V3>();
        var joinedSources = new List<int>();
        var joinedCoordinates = new List<double>();
        var joinedTriangles = new List<TextureChartTriangle>(triangles.Count);
        foreach (var triangle in triangles)
        {
            cancellation.ThrowIfCancellationRequested();
            var joined = new TextureChartTriangle();
            for (var corner = 0; corner < 3; corner++)
            {
                var root = groups.Find(triangle[corner]);
                if (!keys.TryGetValue(root, out var vertex))
                {
                    vertex = keys.Count;
                    keys.Add(root, vertex);
                    joinedPoints.Add(points[root]);
                    joinedSources.Add(sources[root]);
                    joinedCoordinates.Add(coordinates[root * 2]);
                    joinedCoordinates.Add(coordinates[root * 2 + 1]);
                }

                joined[corner] = vertex;
            }

            joinedTriangles.Add(joined);
        }

        var chart = new TextureChartMesh(joinedPoints.ToArray(), joinedTriangles, joinedSources, area);
        return new TextureChartParameterization(chart, joinedCoordinates.ToArray(), false);
    }

    private static bool Near(double[] coordinates, int first, int second, double tolerance)
    {
        var x = coordinates[first * 2] - coordinates[second * 2];
        var y = coordinates[first * 2 + 1] - coordinates[second * 2 + 1];
        return x * x + y * y <= tolerance * tolerance;
    }
}
