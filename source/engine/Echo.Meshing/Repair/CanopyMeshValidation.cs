using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

internal static class CanopyMeshValidation
{
    public static HashSet<int> FindUnsafeVertices(Surface source, CanopyVertexClusters clusters,
        List<int> kept, SurfaceTriangleIndex fixedGeometry, ReadOnlySpan<bool> moving,
        CancellationToken cancellation, WorkBuffers? work)
    {
        var reader = new SurfaceGeometryReader(source);
        var rejected = new HashSet<int>();
        var firstEdges = new Dictionary<SurfaceEdge, int>();
        var secondEdges = new Dictionary<SurfaceEdge, int>();
        var links = new Dictionary<int, List<SurfaceEdge>>();
        using var usedBuffer = new PooledBuffer<bool>(source.Vertices.Count);
        var used = usedBuffer.Span;
        foreach (var index in kept)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            var mapped = clusters.Map(face);
            var old = reader.Triangle(face);
            var triangle = clusters.Triangle(face);
            var normal = (triangle.B - triangle.A).Cross(triangle.C - triangle.A);
            var originalNormal = (old.B - old.A).Cross(old.C - old.A);
            if (normal.Length < 1e-12 || normal.Dot(originalNormal) <= 0)
            {
                Reject(face, rejected);
            }

            for (var corner = 0; corner < 3; corner++)
            {
                used[mapped[corner]] = true;
                if (clusters.Changed(face[corner]))
                {
                    if (!links.TryGetValue(mapped[corner], out var fan))
                    {
                        fan = [];
                        links.Add(mapped[corner], fan);
                    }

                    fan.Add(new(mapped[(corner + 1) % 3], mapped[(corner + 2) % 3]));
                }

                var a = mapped[corner];
                var b = mapped[(corner + 1) % 3];
                var edge = new SurfaceEdge(Math.Min(a, b), Math.Max(a, b));
                if (!firstEdges.TryAdd(edge, index))
                {
                    var firstFace = reader.Face(firstEdges[edge]);
                    var consistent = !HasDirectedEdge(clusters.Map(firstFace), a, b);
                    if (!secondEdges.TryAdd(edge, index) || !consistent)
                    {
                        Reject(firstFace, rejected);
                        Reject(reader.Face(secondEdges[edge]), rejected);
                        Reject(face, rejected);
                    }
                }
            }
        }

        // Only changed edges need connectivity checks. Keeping every rock
        // edge in resident dictionaries would scale scratch memory with the
        // entire scan rather than the canopy under consideration.
        using var batch = new PooledBuffer<SurfaceTriangleVertices>(4096);
        for (var start = 0; start < moving.Length;)
        {
            cancellation.ThrowIfCancellationRequested();
            var faces = batch.Span[..Math.Min(batch.Count, moving.Length - start)];
            reader.ReadFaces(start, faces);
            foreach (var original in faces)
            {
                var index = start++;
                if (moving[index])
                {
                    continue;
                }

                var face = clusters.Map(original);
                // An edge can meet a moving face only at two of its used vertices.
                var touchesEdge = used[face.A] ? used[face.B] || used[face.C] : used[face.B] && used[face.C];
                if (!touchesEdge)
                {
                    continue;
                }

                for (var corner = 0; corner < 3; corner++)
                {
                    var a = face[corner];
                    var b = face[(corner + 1) % 3];
                    var edge = new SurfaceEdge(Math.Min(a, b), Math.Max(a, b));
                    if (firstEdges.TryGetValue(edge, out var firstIndex))
                    {
                        var firstFace = reader.Face(firstIndex);
                        var consistent = !HasDirectedEdge(clusters.Map(firstFace), a, b);
                        if (!secondEdges.TryAdd(edge, index) || !consistent)
                        {
                            Reject(firstFace, rejected);
                            Reject(reader.Face(secondEdges[edge]), rejected);
                        }
                    }
                }
            }
        }

        foreach (var pair in links)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!ConnectedFan(pair.Value))
            {
                rejected.Add(pair.Key);
            }
        }

        // Do not erase an entire small plant merely because it fits in one cell.
        for (var vertex = 0; vertex < source.Vertices.Count; vertex++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (clusters.Changed(vertex) && !used[clusters.Map(vertex)])
            {
                rejected.Add(vertex);
            }
        }

        var candidates = new DynamicTriangleIndex(work);
        foreach (var index in kept)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            var triangle = clusters.Triangle(face);
            if (fixedGeometry.Intersects(triangle, moving) || candidates.Intersects(triangle))
            {
                Reject(face, rejected);
            }

            candidates.Add(triangle);
        }

        return rejected;
    }

    private static bool HasDirectedEdge(SurfaceTriangleVertices face, int a, int b)
    {
        for (var corner = 0; corner < 3; corner++)
        {
            if (face[corner] == a && face[(corner + 1) % 3] == b)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ConnectedFan(List<SurfaceEdge> links)
    {
        var neighbours = new Dictionary<int, List<int>>();
        foreach (var link in links)
        {
            if (!neighbours.TryGetValue(link.A, out var a))
            {
                a = [];
                neighbours.Add(link.A, a);
            }

            if (!neighbours.TryGetValue(link.B, out var b))
            {
                b = [];
                neighbours.Add(link.B, b);
            }

            a.Add(link.B);
            b.Add(link.A);
        }

        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(links[0].A);
        while (pending.TryPop(out var vertex))
        {
            if (!visited.Add(vertex))
            {
                continue;
            }

            foreach (var neighbour in neighbours[vertex])
            {
                pending.Push(neighbour);
            }
        }

        return visited.Count == neighbours.Count;
    }

    private static void Reject(SurfaceTriangleVertices face, HashSet<int> rejected)
    {
        rejected.Add(face.A);
        rejected.Add(face.B);
        rejected.Add(face.C);
    }
}
