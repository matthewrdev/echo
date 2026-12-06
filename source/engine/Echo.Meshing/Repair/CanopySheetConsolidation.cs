using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;

namespace Echo.Meshing.Repair;

internal static class CanopySheetConsolidation
{
    public static List<int> Consolidate(Surface source, CanopyVertexClusters clusters, List<int> faces,
        double cellSize, CancellationToken cancellation)
    {
        var reader = new SurfaceGeometryReader(source);
        var triangles = new Dictionary<SurfaceTriangleVertices, int>();
        var edges = new Dictionary<SurfaceEdge, List<int>>();
        foreach (var index in faces)
        {
            cancellation.ThrowIfCancellationRequested();
            var original = reader.Face(index);
            if (!clusters.Changed(original))
            {
                continue;
            }

            var face = clusters.Map(original);
            triangles.TryAdd(Key(face.A, face.B, face.C), index);
            for (var corner = 0; corner < 3; corner++)
            {
                var a = face[corner];
                var b = face[(corner + 1) % 3];
                var edge = new SurfaceEdge(Math.Min(a, b), Math.Max(a, b));
                if (!edges.TryGetValue(edge, out var adjacent))
                {
                    adjacent = [];
                    edges.Add(edge, adjacent);
                }

                adjacent.Add(index);
            }
        }

        var removed = new HashSet<int>();
        foreach (var pair in edges)
        {
            cancellation.ThrowIfCancellationRequested();
            // Four coarse corners can retain both triangulations of the same
            // canopy quad. Exact triangle deduplication cannot recognise that
            // overlap. Retain one diagonal only, without inventing new faces.
            if (pair.Value.Count != 2)
            {
                continue;
            }

            var first = pair.Value[0];
            var second = pair.Value[1];
            if (removed.Contains(first) || removed.Contains(second))
            {
                continue;
            }

            var a = pair.Key.A;
            var b = pair.Key.B;
            var c = Opposite(clusters.Map(reader.Face(first)), a, b);
            var d = Opposite(clusters.Map(reader.Face(second)), a, b);
            var complete = c != d && triangles.TryGetValue(Key(a, c, d), out _)
                && triangles.TryGetValue(Key(b, c, d), out _);
            if (!complete || !IsThinConvexQuad(clusters, a, b, c, d, cellSize))
            {
                continue;
            }

            var third = triangles[Key(a, c, d)];
            var fourth = triangles[Key(b, c, d)];
            if (removed.Contains(third) || removed.Contains(fourth))
            {
                continue;
            }

            var triangle = clusters.Triangle(reader.Face(first));
            var normal = (triangle.B - triangle.A).Cross(triangle.C - triangle.A).Unit;
            var aligned = Aligned(reader, first, normal) && Aligned(reader, second, normal)
                && Aligned(reader, third, normal) && Aligned(reader, fourth, normal);
            if (!aligned)
            {
                continue;
            }

            // The diagonal containing the lowest vertex is independent of
            // source winding, face enumeration and the source photograph.
            if (a < Math.Min(c, d))
            {
                removed.Add(third);
                removed.Add(fourth);
            }
            else
            {
                removed.Add(first);
                removed.Add(second);
            }
        }

        return removed.Count == 0 ? faces : faces.Where(index => !removed.Contains(index)).ToList();
    }

    private static bool IsThinConvexQuad(CanopyVertexClusters clusters, int first, int second, int third, int fourth, double cellSize)
    {
        var a = clusters.Position(first);
        var b = clusters.Position(second);
        var c = clusters.Position(third);
        var d = clusters.Position(fourth);
        var normal = (b - a).Cross(c - a).Unit;
        if (Math.Abs((d - a).Dot(normal)) > cellSize * .1)
        {
            return false;
        }

        var sideC = (b - a).Cross(c - a).Dot(normal);
        var sideD = (b - a).Cross(d - a).Dot(normal);
        var sideA = (d - c).Cross(a - c).Dot(normal);
        var sideB = (d - c).Cross(b - c).Dot(normal);
        return sideC * sideD < -1e-20 && sideA * sideB < -1e-20;
    }

    private static bool Aligned(SurfaceGeometryReader reader, int face, V3 normal)
    {
        var triangle = reader.Triangle(reader.Face(face));
        var original = (triangle.B - triangle.A).Cross(triangle.C - triangle.A).Unit;
        return Math.Abs(original.Dot(normal)) >= .8;
    }

    private static int Opposite(SurfaceTriangleVertices face, int a, int b)
    {
        return face.A != a && face.A != b ? face.A : face.B != a && face.B != b ? face.B : face.C;
    }

    private static SurfaceTriangleVertices Key(int a, int b, int c)
    {
        var low = Math.Min(a, Math.Min(b, c));
        var high = Math.Max(a, Math.Max(b, c));
        return new(low, (int)((long)a + b + c - low - high), high);
    }
}
