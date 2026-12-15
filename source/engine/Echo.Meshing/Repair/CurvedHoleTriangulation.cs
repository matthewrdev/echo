using System.Buffers;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Repair;

internal static class CurvedHoleTriangulation
{
    public static List<int[]>? Fill(Surface mesh, List<int> loop, BinaryHashIndex<SurfaceEdge, RepairEdge> edges,
        SurfaceTriangleIndex surface, CancellationToken cancellation, WorkBuffers? work = null, double qualityWeight = .02)
    {
        using var scratch = work?.CreateScope(preferResident: true);
        var count = loop.Count;
        var before = ArrayPool<int>.Shared.Rent(count);
        var after = ArrayPool<int>.Shared.Rent(count);
        var points = ArrayPool<V3>.Shared.Rent(count);
        var normals = ArrayPool<V3>.Shared.Rent(count);
        var active = ArrayPool<bool>.Shared.Rent(count);
        try
        {
            var reader = new SurfaceGeometryReader(mesh);
            for (var index = 0; index < count; index++)
            {
                before[index] = (index + count - 1) % count;
                after[index] = (index + 1) % count;
                points[index] = reader.Vertex(loop[index]);
                active[index] = true;
            }

            for (var index = 0; index < count; index++)
            {
                var a = loop[index];
                var b = loop[after[index]];
                var edge = edges[new SurfaceEdge(Math.Min(a, b), Math.Max(a, b))];
                // Only the original open edges belong to a repair loop.
                if (edge.Halfedge < 0)
                {
                    return null;
                }

                normals[index] = SurfaceBoundaryLoops.FaceNormal(reader, reader.Face(edge.Halfedge / 3)).Unit;
            }

            var pending = new PriorityQueue<int, double>();
            var patch = new List<int[]>();
            var patchGeometry = new DynamicTriangleIndex(scratch);
            var remaining = count;
            var lastRetryRemaining = count;
            void Enqueue(int index)
            {
                var a = points[before[index]];
                var b = points[index];
                var c = points[after[index]];
                var cross = (b - a).Cross(c - a);
                var normal = cross.Unit;
                var agreement = Math.Min(normal.Dot(normals[before[index]]), normal.Dot(normals[index]));
                var quality = ((b - a).Length * (b - a).Length + (c - b).Length * (c - b).Length + (a - c).Length * (a - c).Length)
                    / Math.Max(cross.Length, 1e-12);
                pending.Enqueue(index, 1 - agreement + qualityWeight * quality);
            }
            for (var index = 0; index < count; index++)
            {
                Enqueue(index);
            }

            while (remaining > 3)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!pending.TryDequeue(out var index, out _))
                {
                    if (remaining == lastRetryRemaining)
                    {
                        return null;
                    }

                    // A remote boundary vertex can block an ear. Removing that
                    // vertex may unlock the ear without changing either neighbour.
                    lastRetryRemaining = remaining;
                    for (var retry = 0; retry < count; retry++)
                    {
                        if (active[retry])
                        {
                            Enqueue(retry);
                        }
                    }

                    continue;
                }

                if (!active[index])
                {
                    continue;
                }

                var first = before[index];
                var last = after[index];
                var triangle = new SurfaceTriangle(points[first], points[index], points[last]);
                var cross = (triangle.B - triangle.A).Cross(triangle.C - triangle.A);
                var normal = cross.Unit;
                var agreement = normal.Dot(normals[first] + normals[index]);
                var diagonal = new SurfaceEdge(Math.Min(loop[first], loop[last]), Math.Max(loop[first], loop[last]));
                var unsuitable = cross.Length < 1e-10 || agreement <= .05 || edges.ContainsKey(diagonal);
                if (unsuitable || surface.Intersects(triangle))
                {
                    continue;
                }

                var crosses = patchGeometry.Intersects(triangle);
                for (var vertex = 0; vertex < count && !crosses; vertex++)
                {
                    var corner = vertex == first || vertex == index || vertex == last;
                    if (!active[vertex] || corner)
                    {
                        continue;
                    }

                    crosses = SurfaceTriangleIntersection.Crosses(points[vertex], points[after[vertex]], triangle);
                    var offset = points[vertex] - triangle.A;
                    if (Math.Abs(offset.Dot(normal)) < 1e-8)
                    {
                        var inside = (triangle.B - triangle.A).Cross(offset).Dot(normal) >= -1e-10
                            && (triangle.C - triangle.B).Cross(points[vertex] - triangle.B).Dot(normal) >= -1e-10
                            && (triangle.A - triangle.C).Cross(points[vertex] - triangle.C).Dot(normal) >= -1e-10;
                        crosses |= inside;
                    }
                }

                if (crosses)
                {
                    continue;
                }

                patch.Add([loop[first], loop[index], loop[last]]);
                patchGeometry.Add(triangle);
                active[index] = false;
                after[first] = last;
                before[last] = first;
                normals[first] = normal;
                remaining--;
                Enqueue(first);
                Enqueue(last);
            }

            var start = Array.FindIndex(active, 0, count, value => value);
            var middle = after[start];
            var end = after[middle];
            var final = new SurfaceTriangle(points[start], points[middle], points[end]);
            var finalNormal = (final.B - final.A).Cross(final.C - final.A);
            var degenerate = finalNormal.Length < 1e-10 || finalNormal.Unit.Dot(normals[start] + normals[middle] + normals[end]) <= .05;
            if (degenerate || surface.Intersects(final) || patchGeometry.Intersects(final))
            {
                return null;
            }

            patch.Add([loop[start], loop[middle], loop[end]]);
            return patch;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(before);
            ArrayPool<int>.Shared.Return(after);
            ArrayPool<V3>.Shared.Return(points);
            ArrayPool<V3>.Shared.Return(normals);
            ArrayPool<bool>.Shared.Return(active);
        }
    }
}
