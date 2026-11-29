using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Resources;
using System.Runtime.InteropServices;

namespace Echo.Tiling;

public static class TileGeometry
{
    public static bool BelongsTo(Surface surface, int face, TileRegion region, IEnumerable<int> steps)
    {
        foreach (var step in steps)
        {
            if (Quadrant(surface, face, region) != step)
            {
                return false;
            }

            region = region.Child(step);
        }

        return true;
    }

    public static int Quadrant(Surface surface, int face, TileRegion region)
    {
        var triangle = surface.Faces[face];
        var a = surface.Vertices[triangle[0]];
        var b = surface.Vertices[triangle[1]];
        var c = surface.Vertices[triangle[2]];
        return region.Quadrant((a[0] + b[0] + c[0]) / 3, (a[1] + b[1] + c[1]) / 3);
    }

    public static Surface Extract(Surface source, IEnumerable<int> faces, IList<double[]>? uvs = null,
        List<double[]>? outputUvs = null, CancellationToken cancellation = default, WorkBuffers? work = null)
    {
        var tile = new Surface();
        if (faces is ICollection<int> collection)
        {
            tile.Faces = new List<int[]>(collection.Count);
        }

        using var vertices = new TileVertexMap(source.Vertices.Count, work);
        var assignedPhotos = source.SourceImages.Count == source.Faces.Count;
        foreach (var face in faces)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = new int[3];
            var sourceTriangle = source.Faces[face];
            for (var corner = 0; corner < triangle.Length; corner++)
            {
                var original = sourceTriangle[corner];
                var local = vertices.GetOrAdd(original, tile.Vertices.Count);
                if (local == tile.Vertices.Count)
                {
                    tile.Vertices.Add(source.Vertices[original]);
                    if (uvs != null)
                    {
                        outputUvs!.Add(uvs[original]);
                    }
                }

                triangle[corner] = local;
            }

            tile.Faces.Add(triangle);
            if (assignedPhotos)
            {
                tile.SourceImages.Add(source.SourceImages[face]);
            }
        }

        return tile;
    }

    public static bool[] BoundaryVertices(Surface surface, CancellationToken cancellation = default,
        Action<OperationProgress>? progress = null)
    {
        var locked = new bool[surface.Vertices.Count];
        BoundaryVertices(surface, locked.AsSpan(), cancellation, progress);
        return locked;
    }

    internal static void BoundaryVertices(Surface surface, Span<bool> locked, CancellationToken cancellation,
        Action<OperationProgress>? progress)
    {
        locked.Clear();
        // Keep both vertex IDs in the hash. UInt64's default high/low XOR
        // puts many edges between nearby vertex IDs in the same bucket.
        var edges = new Dictionary<TileEdge, int>(surface.Faces.Count);
        var processed = 0;
        progress?.Invoke(new OperationProgress("Count tile edges", "Counting shared edges…", 0, surface.Faces.Count, "triangles"));
        foreach (var triangle in surface.Faces)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var corner = 0; corner < 3; corner++)
            {
                var first = triangle[corner];
                var second = triangle[(corner + 1) % 3];
                var edge = new TileEdge(Math.Min(first, second), Math.Max(first, second));
                ref var count = ref CollectionsMarshal.GetValueRefOrAddDefault(edges, edge, out _);
                count++;
            }

            processed++;
            if (processed % 16384 == 0 || processed == surface.Faces.Count)
            {
                progress?.Invoke(new OperationProgress("Count tile edges", $"Counted edges for {processed:N0} triangles.",
                    processed, surface.Faces.Count, "triangles"));
            }
        }

        processed = 0;
        progress?.Invoke(new OperationProgress("Lock boundary vertices", "Identifying open and non-manifold edges…", 0, edges.Count, "edges"));
        foreach (var entry in edges)
        {
            cancellation.ThrowIfCancellationRequested();
            if (entry.Value != 2)
            {
                locked[entry.Key.First] = true;
                locked[entry.Key.Second] = true;
            }

            processed++;
            if (processed % 16384 == 0 || processed == edges.Count)
            {
                progress?.Invoke(new OperationProgress("Lock boundary vertices", $"Checked {processed:N0} shared edges.",
                    processed, edges.Count, "edges"));
            }
        }

    }

    public static List<List<int>> ReductionGroups(Surface surface, int faceLimit, CancellationToken cancellation)
    {
        var centres = new V3[surface.Faces.Count];
        for (var index = 0; index < centres.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = surface.Faces[index];
            centres[index] = (new V3(surface.Vertices[face[0]]) + new V3(surface.Vertices[face[1]]) +
                new V3(surface.Vertices[face[2]])) / 3;
        }

        var groups = new List<List<int>>();
        var allFaces = new List<int>(centres.Length);
        for (var index = 0; index < centres.Length; index++)
        {
            allFaces.Add(index);
        }

        Split(allFaces);
        return groups;

        void Split(List<int> indices)
        {
            cancellation.ThrowIfCancellationRequested();
            if (indices.Count <= faceLimit)
            {
                groups.Add(indices);
                return;
            }

            var minimum = centres[indices[0]];
            var maximum = minimum;
            foreach (var index in indices)
            {
                var centre = centres[index];
                minimum = new V3(Math.Min(minimum.X, centre.X), Math.Min(minimum.Y, centre.Y), Math.Min(minimum.Z, centre.Z));
                maximum = new V3(Math.Max(maximum.X, centre.X), Math.Max(maximum.Y, centre.Y), Math.Max(maximum.Z, centre.Z));
            }

            var span = maximum - minimum;
            var axis = span.X >= span.Y && span.X >= span.Z ? 0 : span.Y >= span.Z ? 1 : 2;
            var middle = At(minimum, axis) + At(span, axis) * .5;
            var low = new List<int>();
            var high = new List<int>();
            foreach (var index in indices)
            {
                var group = At(centres[index], axis) < middle ? low : high;
                group.Add(index);
            }

            // Coincident centroids cannot be usefully separated spatially.
            if (low.Count == 0 || high.Count == 0)
            {
                var half = indices.Count / 2;
                low = indices.GetRange(0, half);
                high = indices.GetRange(half, indices.Count - half);
            }

            Split(low);
            Split(high);
        }

        static double At(V3 point, int axis) => axis switch
        {
            0 => point.X,
            1 => point.Y,
            _ => point.Z
        };
    }

    public static double[][] Bounds(Surface surface)
    {
        var minimum = (double[])surface.Vertices[0].Clone();
        var maximum = (double[])minimum.Clone();
        foreach (var vertex in surface.Vertices)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                minimum[axis] = Math.Min(minimum[axis], vertex[axis]);
                maximum[axis] = Math.Max(maximum[axis], vertex[axis]);
            }
        }

        return [minimum, maximum];
    }
}
