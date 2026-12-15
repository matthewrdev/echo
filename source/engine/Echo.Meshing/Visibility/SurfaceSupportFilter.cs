using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Repair;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Visibility;

public static class SurfaceSupportFilter
{
    public static bool HasGaps(Surface surface, CancellationToken cancellation, WorkBuffers? work = null)
    {
        var loops = SurfaceBoundaryLoops.Find(surface, cancellation, work);
        var count = 0;
        foreach (var loop in loops)
        {
            if (++count > 1)
            {
                return true;
            }

            var origin = new V3(surface.Vertices[loop.Vertices[0]]);
            var area = new V3();
            for (var index = 0; index < loop.Vertices.Count; index++)
            {
                var point = new V3(surface.Vertices[loop.Vertices[index]]);
                var next = new V3(surface.Vertices[loop.Vertices[(index + 1) % loop.Vertices.Count]]);
                area += (next - origin).Cross(point - origin);
            }

            if (area.Dot(loop.AdjacentNormal) > 1e-12)
            {
                return true;
            }
        }

        return false;
    }

    public static Surface Filter(Surface reconstruction, Surface observed, double maximumDistance, CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!(maximumDistance > 0) || !double.IsFinite(maximumDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumDistance));
        }

        using var reference = new ObservedSurfaceIndex(observed, cancellation, work);
        return Filter(reconstruction, reference, maximumDistance, cancellation, work, progress);
    }

    public static Surface Filter(Surface reconstruction, ObservedSurfaceIndex observed, double maximumDistance,
        CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!(maximumDistance > 0) || !double.IsFinite(maximumDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumDistance));
        }

        using var scratch = work?.CreateScope();
        var index = observed.Index;
        var reader = new SurfaceGeometryReader(reconstruction);
        IList<double> reach = scratch?.List(new DoubleRecordCodec()) ?? new List<double>(reconstruction.Vertices.Count);
        var points = new V3[4096];
        var distances = new double[points.Length];
        var options = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = work?.Resources?.WorkerLimit ?? Echo.Resources.ResourceSizing.Workers(points.Length, minimumItems: 128)
        };
        for (var start = 0; start < reconstruction.Vertices.Count; start += points.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = Math.Min(points.Length, reconstruction.Vertices.Count - start);
            reader.ReadVertices(start, points.AsSpan(0, count));
            Parallel.For(0, count, options, vertex =>
            {
                var nearest = index.Nearest(points[vertex], maximumDistance);
                distances[vertex] = nearest.Normal.Length > .5
                    ? maximumDistance - Math.Sqrt(nearest.DistanceSquared) : double.NegativeInfinity;
            });
            if (reach is PagedList<double> paged)
            {
                paged.AddRange(distances.AsSpan(0, count));
            }
            else
            {
                for (var vertex = 0; vertex < count; vertex++)
                {
                    reach.Add(distances[vertex]);
                }
            }

            progress?.Invoke(new("Surface support", "Checking completion against the observed surface.", start + count, reconstruction.Vertices.Count, "vertices"));
        }

        var result = work?.Surface() ?? new Surface();
        var writer = new SurfaceGeometryWriter(result);
        Span<int> output = stackalloc int[3];
        using var lookupBuffer = scratch == null ? new PooledBuffer<int>(reconstruction.Vertices.Count, -1) : null;
        IList<int> lookup = scratch?.Filled(reconstruction.Vertices.Count, -1, new IntRecordCodec(), cancellation) ?? lookupBuffer!;
        for (var faceIndex = 0; faceIndex < reconstruction.Faces.Count; faceIndex++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(faceIndex);
            var a = reader.Vertex(face.A);
            var b = reader.Vertex(face.B);
            var c = reader.Vertex(face.C);
            var normal = (b - a).Cross(c - a).Unit;
            var validNormal = normal.Length > .5;
            var firstReach = reach[face.A];
            var secondReach = reach[face.B];
            var thirdReach = reach[face.C];
            var nearSurface = firstReach >= 0 && secondReach >= 0 && thirdReach >= 0;
            if (!validNormal || !nearSurface)
            {
                continue;
            }

            // Supported corners alone can bridge an unobserved gap. Check the
            // interior and edges as well, without assuming consistent scan winding.
            // If the whole triangle is within one measured neighbour's distance
            // budget, the triangle inequality proves support without more BVH walks.
            var ab = (b - a).Length;
            var bc = (c - b).Length;
            var ca = (a - c).Length;
            var locallySupported = Math.Max(ab, ca) <= firstReach
                || Math.Max(ab, bc) <= secondReach || Math.Max(bc, ca) <= thirdReach;
            var sampledFootprint = locallySupported || index.Nearest((a + b + c) / 3, maximumDistance).Normal.Length > .5
                && index.Nearest((a + b) * .5, maximumDistance).Normal.Length > .5
                && index.Nearest((b + c) * .5, maximumDistance).Normal.Length > .5
                && index.Nearest((c + a) * .5, maximumDistance).Normal.Length > .5;
            if (!sampledFootprint)
            {
                continue;
            }

            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = face[corner];
                var mapped = lookup[vertex];
                if (mapped < 0)
                {
                    mapped = result.Vertices.Count;
                    writer.AddVertex(reader.Vertex(vertex));
                    lookup[vertex] = mapped;
                }

                output[corner] = mapped;
            }

            writer.AddFace(new SurfaceTriangleVertices(output[0], output[1], output[2]));
        }

        return result;
    }
}
