using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

/// <summary>
/// Moves notch triangles to the neighbouring chart that already holds two of their
/// edges. All three corners then have coordinates in that chart, so the triangle is
/// placed without solving, and removing it leaves the source chart's map unchanged.
/// Each move shortens the combined seam, reducing gutter area and packing gaps.
/// </summary>
internal static class TextureChartBoundarySmoother
{
    public static List<TexturePatch> Smooth(TextureChartGeometry geometry, List<TexturePatch> patches,
        IReadOnlyList<int>? groups, CancellationToken cancellation, TextureChartDiagnostics? diagnostics = null)
    {
        const int passes = 4;
        var faceCount = geometry.Surface.Faces.Count;
        var owner = new int[faceCount];
        Array.Fill(owner, -1);
        var edges = new Dictionary<long, long>[patches.Count];
        for (var index = 0; index < patches.Count; index++)
        {
            edges[index] = [];
            var patch = patches[index];
            for (var entry = 0; entry < patch.Faces.Count; entry++)
            {
                owner[patch.Faces[entry]] = index;
                AddEdges(geometry, patch, patch.Triangles[entry], edges[index]);
            }
        }

        var overlap = patches.Select(patch => new TextureChartOverlapIndex(patch)).ToArray();
        var changed = new bool[patches.Count];
        var moved = 0;
        for (var pass = 0; pass < passes; pass++)
        {
            var movedThisPass = 0;
            for (var face = 0; face < faceCount; face++)
            {
                if (face % 65536 == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                var source = owner[face];
                var target = source < 0 ? -1 : NotchTarget(geometry, owner, face, source);
                if (target < 0)
                {
                    continue;
                }

                var compatible = groups == null || groups[face] == groups[patches[target].Faces[0]];
                var triangle = compatible ? PlaceTriangle(geometry, patches[target], edges[target], overlap[target], face) : null;
                if (triangle == null)
                {
                    continue;
                }

                Remove(geometry, patches[source], edges[source], overlap[source], face);
                patches[target].Faces.Add(face);
                patches[target].Triangles.Add(triangle);
                overlap[target].Add(triangle);
                AddEdges(geometry, patches[target], triangle, edges[target]);
                owner[face] = target;
                changed[source] = true;
                changed[target] = true;
                movedThisPass++;
            }

            moved += movedThisPass;
            if (movedThisPass == 0)
            {
                break;
            }
        }

        if (diagnostics != null)
        {
            diagnostics.SmoothedBoundaryFaces += moved;
        }

        var result = new List<TexturePatch>(patches.Count);
        for (var index = 0; index < patches.Count; index++)
        {
            if (patches[index].Faces.Count == 0)
            {
                continue;
            }

            if (changed[index])
            {
                PruneCoordinates(patches[index]);
            }

            result.Add(patches[index]);
        }

        return result;
    }

    // A chart holding at least two edges of a face owns all three of its corners.
    private static int NotchTarget(TextureChartGeometry geometry, int[] owner, int face, int source)
    {
        var first = -1;
        var second = -1;
        var third = -1;
        for (var edge = 0; edge < 3; edge++)
        {
            var adjacent = geometry.Neighbours[face * 3 + edge];
            var other = adjacent < 0 ? -1 : owner[adjacent];
            if (edge == 0)
            {
                first = other;
            }
            else if (edge == 1)
            {
                second = other;
            }
            else
            {
                third = other;
            }
        }

        if (first >= 0 && first != source && (first == second || first == third))
        {
            return first;
        }

        return second >= 0 && second != source && second == third ? second : -1;
    }

    private static int[]? PlaceTriangle(TextureChartGeometry geometry, TexturePatch target,
        Dictionary<long, long> edges, TextureChartOverlapIndex overlap, int face)
    {
        var corners = geometry.Surface.Faces[face];
        var welded = new int[3];
        for (var corner = 0; corner < 3; corner++)
        {
            welded[corner] = geometry.WeldedVertices[corners[corner]];
        }

        var keys = new[] { -1, -1, -1 };
        for (var edge = 0; edge < 3; edge++)
        {
            var next = (edge + 1) % 3;
            // The neighbour on a consistently oriented surface traverses the edge backwards.
            if (!edges.TryGetValue(EdgeKey(welded[next], welded[edge]), out var pair))
            {
                continue;
            }

            var fromKey = (int)(pair >> 32);
            var toKey = (int)(pair & 0xffffffffL);
            var conflicting = (keys[next] >= 0 && keys[next] != fromKey) || (keys[edge] >= 0 && keys[edge] != toKey);
            if (conflicting)
            {
                return null;
            }

            keys[next] = fromKey;
            keys[edge] = toKey;
        }

        if (keys.Any(key => key < 0))
        {
            return null;
        }

        var a = target.Coordinates[keys[0]];
        var b = target.Coordinates[keys[1]];
        var c = target.Coordinates[keys[2]];
        var placed = AcceptableStretch(geometry, corners, a, b, c) && !Overlaps(target, overlap, keys, a, b, c);
        return placed ? keys : null;
    }

    // Matches the unwrap's "appreciable stretch" limits for a single triangle.
    private static bool AcceptableStretch(TextureChartGeometry geometry, IList<int> corners,
        double[] a, double[] b, double[] c)
    {
        var edge = geometry.Points[corners[1]] - geometry.Points[corners[0]];
        var other = geometry.Points[corners[2]] - geometry.Points[corners[0]];
        var length = edge.Length;
        var doubledArea = edge.Cross(other).Length;
        if (!(length > 0) || !(doubledArea > 0))
        {
            return false;
        }

        var x = edge.Dot(other) / length;
        var y = doubledArea / length;
        var j00 = (b[0] - a[0]) / length;
        var j10 = (b[1] - a[1]) / length;
        var j01 = (c[0] - a[0] - j00 * x) / y;
        var j11 = (c[1] - a[1] - j10 * x) / y;
        var determinant = j00 * j11 - j01 * j10;
        var trace = j00 * j00 + j01 * j01 + j10 * j10 + j11 * j11;
        var maximum = Math.Sqrt((trace + Math.Sqrt(Math.Max(0, trace * trace - 4 * determinant * determinant))) * .5);
        var minimum = determinant / maximum;
        var finite = double.IsFinite(maximum) && minimum > 0;
        return finite && minimum >= .5 && maximum <= 2 && maximum <= minimum * 3;
    }

    // The two shared edges are already the chart's boundary; the new triangle must
    // not contain another chart vertex or cross a boundary edge with its free edge.
    private static bool Overlaps(TexturePatch target, TextureChartOverlapIndex overlap, int[] keys, double[] a, double[] b, double[] c)
    {
        var minimumX = Math.Min(a[0], Math.Min(b[0], c[0]));
        var maximumX = Math.Max(a[0], Math.Max(b[0], c[0]));
        var minimumY = Math.Min(a[1], Math.Min(b[1], c[1]));
        var maximumY = Math.Max(a[1], Math.Max(b[1], c[1]));
        foreach (var (key, point) in overlap.Points(minimumX, maximumX))
        {
            var outside = point[0] < minimumX || point[0] > maximumX || point[1] < minimumY || point[1] > maximumY;
            if (outside || key == keys[0] || key == keys[1] || key == keys[2])
            {
                continue;
            }

            var inside = Cross(a, b, point) > 0 && Cross(b, c, point) > 0 && Cross(c, a, point) > 0;
            if (inside)
            {
                return true;
            }
        }

        foreach (var triangle in overlap.Triangles(minimumX, maximumX))
        {
            for (var edge = 0; edge < 3; edge++)
            {
                var from = triangle[edge];
                var to = triangle[(edge + 1) % 3];
                for (var free = 0; free < 3; free++)
                {
                    var p = keys[free];
                    var q = keys[(free + 1) % 3];
                    var touching = from == p || from == q || to == p || to == q;
                    if (!touching && Crosses(target.Coordinates[from], target.Coordinates[to],
                        target.Coordinates[p], target.Coordinates[q]))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static void Remove(TextureChartGeometry geometry, TexturePatch patch, Dictionary<long, long> edges, TextureChartOverlapIndex overlap, int face)
    {
        var index = patch.Faces.IndexOf(face);
        var triangle = patch.Triangles[index];
        overlap.Remove(triangle);
        for (var edge = 0; edge < 3; edge++)
        {
            var from = geometry.WeldedVertices[patch.SourceVertex(triangle[edge])];
            var to = geometry.WeldedVertices[patch.SourceVertex(triangle[(edge + 1) % 3])];
            edges.Remove(EdgeKey(from, to));
        }

        patch.Faces.RemoveAt(index);
        patch.Triangles.RemoveAt(index);
    }

    private static void AddEdges(TextureChartGeometry geometry, TexturePatch patch, int[] triangle,
        Dictionary<long, long> edges)
    {
        for (var edge = 0; edge < 3; edge++)
        {
            var fromKey = triangle[edge];
            var toKey = triangle[(edge + 1) % 3];
            var from = geometry.WeldedVertices[patch.SourceVertex(fromKey)];
            var to = geometry.WeldedVertices[patch.SourceVertex(toKey)];
            edges[EdgeKey(from, to)] = ((long)fromKey << 32) | (uint)toKey;
        }
    }

    private static void PruneCoordinates(TexturePatch patch)
    {
        var used = patch.Triangles.SelectMany(triangle => triangle).ToHashSet();
        foreach (var key in patch.Coordinates.Keys.Where(key => !used.Contains(key)).ToArray())
        {
            patch.Coordinates.Remove(key);
            patch.SourceVertices.Remove(key);
        }
    }

    private static bool Crosses(double[] a, double[] b, double[] c, double[] d)
    {
        var first = Cross(a, b, c);
        var second = Cross(a, b, d);
        var third = Cross(c, d, a);
        var fourth = Cross(c, d, b);
        return first * second < 0 && third * fourth < 0;
    }

    private static double Cross(double[] a, double[] b, double[] c) =>
        (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);

    private static long EdgeKey(int from, int to) => ((long)from << 32) | (uint)to;
}
