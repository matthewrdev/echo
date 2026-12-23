using Echo.Meshing.Visibility;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage;
using Echo.Storage.Records;
using Echo.Storage.Pages;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

public sealed class SurfaceDetailRefitter : ISurfaceDetailRefitter
{
    public Surface Refit(Surface surface, Surface observed, double maximumDistance, CancellationToken cancellation, WorkBuffers? work = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!double.IsFinite(maximumDistance) || maximumDistance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumDistance));
        }

        if (surface.Faces.Count == 0 || observed.Faces.Count == 0)
        {
            return surface;
        }

        using var index = new ObservedSurfaceIndex(observed, cancellation, work);
        return Refit(surface, index, maximumDistance, cancellation, work);
    }

    public Surface Refit(Surface surface, ObservedSurfaceIndex observed, double maximumDistance, CancellationToken cancellation, WorkBuffers? work = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!double.IsFinite(maximumDistance) || maximumDistance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumDistance));
        }

        if (surface.Faces.Count == 0 || observed.FaceCount == 0)
        {
            return surface;
        }

        return Fit(surface, ProposeObserved, cancellation, work);

        V3? ProposeObserved(V3 position, V3 normal)
        {
            var nearest = observed.Index.Nearest(position, maximumDistance);
            if (nearest.Normal.Dot(normal) < .65)
            {
                return null;
            }

            return normal * (nearest.Position - position).Dot(normal);
        }
    }

    public Surface FitDepth(Surface surface, MeshDepthContext depth, double voxel, double tolerance,
        CancellationToken cancellation, WorkBuffers? work = null)
    {
        cancellation.ThrowIfCancellationRequested();
        return Fit(surface, (point, normal) => DepthSurfaceFit.Step(point, normal, depth.Views, voxel, tolerance), cancellation, work);
    }

    private Surface Fit(Surface surface, Func<V3, V3, V3?> displacement, CancellationToken cancellation, WorkBuffers? work)
    {
        using var scratch = work?.CreateScope(preferResident: true);
        var reader = new SurfaceGeometryReader(surface);
        var topology = SurfaceTopologyBuilder.Build(surface, cancellation, scratch);
        var welded = topology.WeldedVertices;
        var points = scratch?.List(new V3RecordCodec()) ?? new List<V3>(surface.Vertices.Count);
        for (var index = 0; index < welded.Count; index++)
        {
            if (welded[index] == points.Count)
            {
                points.Add(reader.Vertex(index));
            }
        }

        using var headBuffer = scratch == null ? new PooledBuffer<int>(points.Count, -1) : null;
        using var linkBuffer = scratch == null ? new PooledBuffer<int>(topology.Neighbours.Count) : null;
        using var boundaryBuffer = scratch == null ? new PooledBuffer<bool>(points.Count) : null;
        using var faceNormalBuffer = scratch == null ? new PooledBuffer<V3>(surface.Faces.Count) : null;
        using var vertexNormalBuffer = scratch == null ? new PooledBuffer<V3>(points.Count) : null;
        IList<int> heads = scratch?.Filled(points.Count, -1, new IntRecordCodec(), cancellation) ?? headBuffer!;
        IList<int> links = scratch?.Filled(topology.Neighbours.Count, 0, new IntRecordCodec(), cancellation) ?? linkBuffer!;
        IList<bool> boundaries = scratch?.Filled(points.Count, false, new BoolRecordCodec(), cancellation) ?? boundaryBuffer!;
        IList<V3> faceNormals = scratch?.Filled(surface.Faces.Count, default(V3), new V3RecordCodec(), cancellation) ?? faceNormalBuffer!;
        IList<V3> vertexNormals = scratch?.Filled(points.Count, default(V3), new V3RecordCodec(), cancellation) ?? vertexNormalBuffer!;
        for (var index = 0; index < surface.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            var a = points[welded[face[0]]];
            var b = points[welded[face[1]]];
            var c = points[welded[face[2]]];
            var normal = (b - a).Cross(c - a);
            faceNormals[index] = normal;
            for (var corner = 0; corner < 3; corner++)
            {
                var slot = index * 3 + corner;
                var vertex = welded[face[corner]];
                links[slot] = heads[vertex];
                heads[vertex] = slot;
                vertexNormals[vertex] += normal;
                if (topology.Neighbours[slot] < 0)
                {
                    boundaries[vertex] = true;
                    boundaries[welded[face[(corner + 1) % 3]]] = true;
                }
            }
        }

        var fitted = scratch?.List(new V3RecordCodec()) ?? new List<V3>(points.Count);
        foreach (var point in points)
        {
            fitted.Add(point);
        }

        using var collisions = new RefitCollisionGuard(surface, welded, fitted, cancellation, scratch);
        // Search the fixed observations at the original positions in bounded
        // batches. Face checks and collision updates depend on earlier edits.
        ApplySteps(points.Count, Propose, Commit, scratch, cancellation);

        V3? Propose(int vertex)
        {
            if (heads[vertex] < 0 || boundaries[vertex])
            {
                return null;
            }

            var position = points[vertex];
            var normal = vertexNormals[vertex].Unit;
            return displacement(position, normal);
        }

        void Commit(int vertex, V3 step)
        {
            var position = points[vertex];
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var candidate = position + step;
                if (PreservesFaces(reader, welded, heads[vertex], links, faceNormals, fitted, vertex, candidate)
                    && collisions.Allows(vertex, candidate, heads[vertex], links))
                {
                    fitted[vertex] = candidate;
                    collisions.Commit();
                    break;
                }

                step *= .5;
            }
        }

        var output = work?.Surface() ?? new Surface();
        var writer = new BufferedSurfaceGeometryWriter(output);
        foreach (var vertex in welded)
        {
            cancellation.ThrowIfCancellationRequested();
            writer.AddVertex(fitted[vertex]);
        }

        writer.Flush();
        if (surface.Faces is PagedList<int[]>)
        {
            foreach (var face in reader.EnumerateFaces(cancellation))
            {
                writer.AddFace(face);
            }

            writer.Flush();
        }
        else
        {
            foreach (var face in surface.Faces)
            {
                cancellation.ThrowIfCancellationRequested();
                output.Faces.Add(face);
            }
        }

        foreach (var image in surface.SourceImages)
        {
            output.SourceImages.Add(image);
        }

        return output;
    }

    private void ApplySteps(int count, Func<int, V3?> propose, Action<int, V3> commit, WorkBuffers? work, CancellationToken cancellation)
    {
        const int capacity = 16384;
        var resources = work?.Resources;
        using var reservation = count >= capacity ? work?.TryReserveMemory(32L * capacity + 256) : null;
        using var lease = reservation == null ? null : resources?.TryAcquire(new Echo.Resources.ResourceRequest(
            "Find observed detail", capacity, 0, MinimumItemsPerWorker: 512), cancellation);
        var workers = lease?.Allocation.Workers ?? (resources == null ? Echo.Resources.ResourceSizing.Processors() : 1);
        if (reservation == null || workers < 2)
        {
            for (var vertex = 0; vertex < count; vertex++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (propose(vertex) is { } step)
                {
                    commit(vertex, step);
                }
            }

            return;
        }

        var steps = new V3?[capacity];
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        for (var start = 0; start < count;)
        {
            var length = Math.Min(capacity, count - start);
            Parallel.For(0, length, options, offset => steps[offset] = propose(start + offset));
            for (var offset = 0; offset < length; offset++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (steps[offset] is { } step)
                {
                    commit(start + offset, step);
                }
            }

            start += length;
        }
    }

    private bool PreservesFaces(SurfaceGeometryReader reader, IList<int> welded, int first, IList<int> links,
        IList<V3> faceNormals, IList<V3> fitted, int vertex, V3 candidate)
    {
        for (var slot = first; slot >= 0; slot = links[slot])
        {
            var index = slot / 3;
            var face = reader.Face(index);
            var a = Position(welded[face[0]], vertex, fitted, candidate);
            var b = Position(welded[face[1]], vertex, fitted, candidate);
            var c = Position(welded[face[2]], vertex, fitted, candidate);
            var normal = (b - a).Cross(c - a);
            var original = faceNormals[index];
            var length = normal.Length;
            if (length < original.Length * .6 || normal.Dot(original) < length * original.Length * .85)
            {
                return false;
            }
        }

        return true;
    }

    private V3 Position(int vertex, int moved, IList<V3> fitted, V3 candidate) => vertex == moved ? candidate : fitted[vertex];
}
