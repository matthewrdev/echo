using Echo.Texturing.Charts;
using Echo.Geometry;
using Echo.Texturing.Layout;

namespace Echo.Tests;

internal static class ReferenceTextureChartStitcher
{
    public static TexturePatch? Join(TextureChartGeometry geometry, TexturePatch first, TexturePatch second,
        CancellationToken cancellation, bool compactAtlas, TextureChartDiagnostics? diagnostics, string phase)
    {
        cancellation.ThrowIfCancellationRequested();
        var firstKeys = Keys(first, 0);
        var secondKeys = Keys(second, firstKeys.Count);
        var seams = Seams(geometry, first, second, firstKeys, secondKeys, cancellation);
        if (seams.Count == 0)
        {
            return null;
        }

        var sources = firstKeys.Keys.Select(first.SourceVertex).Concat(secondKeys.Keys.Select(second.SourceVertex)).ToArray();
        var points = sources.Select(source => geometry.Points[source]).ToArray();
        var original = firstKeys.Keys.SelectMany(key => first.Coordinates[key])
            .Concat(secondKeys.Keys.SelectMany(key => second.Coordinates[key])).ToArray();
        var triangles = first.Triangles.Select(triangle => triangle.Select(key => firstKeys[key]).ToArray())
            .Concat(second.Triangles.Select(triangle => triangle.Select(key => secondKeys[key]).ToArray())).ToList();
        var faces = first.Faces.Concat(second.Faces).ToList();
        var area = faces.Sum(face => geometry.Areas[face]);
        foreach (var seam in seams.OrderByDescending(seam => seam.Length).ThenBy(seam => seam.FirstA)
            .ThenBy(seam => seam.SecondA).Take(3))
        {
            cancellation.ThrowIfCancellationRequested();
            var coordinates = Align(original, firstKeys.Count, seam);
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

    private static Dictionary<int, int> Keys(TexturePatch patch, int offset)
    {
        var keys = new Dictionary<int, int>(patch.Coordinates.Count);
        foreach (var key in patch.Coordinates.Keys)
        {
            keys.Add(key, offset + keys.Count);
        }

        return keys;
    }

    private static List<TextureChartSeam> Seams(TextureChartGeometry geometry, TexturePatch first, TexturePatch second,
        IReadOnlyDictionary<int, int> firstKeys, IReadOnlyDictionary<int, int> secondKeys, CancellationToken cancellation)
    {
        var lookup = new Dictionary<int, int>(second.Faces.Count);
        for (var face = 0; face < second.Faces.Count; face++)
        {
            lookup.Add(second.Faces[face], face);
        }

        var seams = new List<TextureChartSeam>();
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

                    var a = first.Triangles[face][edge];
                    var b = first.Triangles[face][(edge + 1) % 3];
                    var c = second.Triangles[adjacent][(opposite + 1) % 3];
                    var d = second.Triangles[adjacent][opposite];
                    var length = (geometry.Points[first.SourceVertex(a)] - geometry.Points[first.SourceVertex(b)]).Length;
                    seams.Add(new TextureChartSeam(firstKeys[a], firstKeys[b], secondKeys[c], secondKeys[d], length));
                    break;
                }
            }
        }

        return seams;
    }

    private static double[]? Align(double[] original, int firstVertices, TextureChartSeam seam)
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
        var coordinates = (double[])original.Clone();
        for (var vertex = firstVertices; vertex < original.Length / 2; vertex++)
        {
            var x = original[vertex * 2] - original[seam.SecondA * 2];
            var y = original[vertex * 2 + 1] - original[seam.SecondA * 2 + 1];
            coordinates[vertex * 2] = original[seam.FirstA * 2] + real * x - imaginary * y;
            coordinates[vertex * 2 + 1] = original[seam.FirstA * 2 + 1] + imaginary * x + real * y;
        }

        return coordinates;
    }

    private static TextureChartParameterization Weld(V3[] points, int[] sources, List<int[]> triangles,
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
        var joinedTriangles = new List<int[]>(triangles.Count);
        foreach (var triangle in triangles)
        {
            cancellation.ThrowIfCancellationRequested();
            var joined = new int[3];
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
