using Echo.Meshing.Boundary;
using Echo.Compute;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Visibility;

public static class SurfaceVisibilityFilter
{
    public static Surface Filter(Surface surface, ProjectData project, ReconstructionScene scene,
        IReadOnlyList<DepthMap> maps, CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null, IComputeService? compute = null, MeshDepthContext? depthContext = null)
    {
        return Filter(surface, (depthContext ?? new MeshDepthContext(project, scene, maps)).Views, project.Settings.CloudDepthTolerance, cancellation, work, progress, compute, project.Settings.ComputeBackend);
    }

    public static Surface Filter(Surface surface, IReadOnlyList<DepthView> views,
        double relativeTolerance, CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null, IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto)
    {
        return Filter(surface, views, relativeTolerance, cancellation, null, work, progress, compute, backend);
    }

    internal static Surface Filter(Surface surface, IReadOnlyList<DepthView> views,
        double relativeTolerance, CancellationToken cancellation, Func<SurfaceTriangle, bool>? retainContradicted,
        WorkBuffers? work = null, Action<OperationProgress>? progress = null, IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto,
        double contourCost = 0)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!(relativeTolerance > 0) || !double.IsFinite(relativeTolerance))
        {
            throw new ArgumentOutOfRangeException(nameof(relativeTolerance));
        }

        using var scratch = work?.CreateScope();
        var origin = views.Count == 0 ? default : views[0].Centre;
        using var acceleration = DepthCompute.Open(compute, backend, views, origin, cancellation);
        var accelerationFailed = false;
        using var snapshot = new SurfaceGeometrySnapshot(surface, cancellation);
        var reader = snapshot.Reader;
        var stage = compute?.Resources ?? work?.Resources;
        var capacity = Math.Max(1, Echo.Resources.ResourceSizing.Batch(surface.Faces.Count,
            (stage?.AvailableBytes ?? 128L << 20) / 8, 192, 65536));
        var batch = new Echo.Resources.AdaptiveBatch(capacity, 8192);
        using var admission = stage?.Schedule("Surface visibility", capacity, 0, stage.WorkerLimit, cancellation, sharedBytes: 192L * capacity);
        var faces = new SurfaceTriangleVertices[capacity];
        var triangles = new SurfaceTriangle[capacity];
        var rejected = new bool[capacity];
        var options = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = admission?.Allocation.Workers ?? Echo.Resources.ResourceSizing.Workers(capacity)
        };
        var result = work?.Surface() ?? new Surface();
        var writer = new SurfaceGeometryWriter(result);
        Span<int> output = stackalloc int[3];
        using var verticesBuffer = scratch == null ? new PooledBuffer<int>(surface.Vertices.Count, -1) : null;
        IList<int> vertices = scratch?.Filled(surface.Vertices.Count, -1, new IntRecordCodec(), cancellation) ?? verticesBuffer!;
        IList<byte>? cuts = null;
        if (contourCost > 0)
        {
            cuts = scratch?.Filled(surface.Faces.Count, (byte)0, new ByteRecordCodec(), cancellation) ?? new byte[surface.Faces.Count];
        }

        var assigned = surface.SourceImages.Count == surface.Faces.Count;
        for (var start = 0; start < surface.Faces.Count;)
        {
            cancellation.ThrowIfCancellationRequested();
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var count = Math.Min(batch.Size, surface.Faces.Count - start);
            reader.ReadFaces(start, faces.AsSpan(0, count));
            for (var index = 0; index < count; index++)
            {
                triangles[index] = reader.Triangle(faces[index]);
            }

            var accelerated = acceleration != null && !accelerationFailed;
            if (accelerated)
            {
                try
                {
                    SurfaceEvidenceCompute.Evaluate(acceleration!, triangles.AsSpan(0, count), origin, views.Count,
                        relativeTolerance, rejected.AsSpan(0, count), cancellation);
                }
                catch (ComputeException) when (backend == ComputeBackend.Auto)
                {
                    stage?.Measure("Surface visibility Metal to CPU", 1, "fallbacks");
                    accelerationFailed = true;
                    accelerated = false;
                }
            }

            if (!accelerated)
            {
                Parallel.For(0, count, options, index =>
                    rejected[index] = SurfaceVisibilityEvidence.Contradicts(triangles[index], views, relativeTolerance));
            }

            for (var index = 0; index < count; index++)
            {
                if (rejected[index] && (retainContradicted == null || !retainContradicted(triangles[index])))
                {
                    if (cuts != null)
                    {
                        cuts[start + index] = BoundaryFaceFlags.Remove;
                    }

                    continue;
                }

                if (cuts != null)
                {
                    continue;
                }

                var face = faces[index];

                for (var corner = 0; corner < 3; corner++)
                {
                    var vertex = corner == 0 ? face.A : corner == 1 ? face.B : face.C;
                    var mapped = vertices[vertex];
                    if (mapped < 0)
                    {
                        mapped = result.Vertices.Count;
                        var triangle = triangles[index];
                        writer.AddVertex(corner == 0 ? triangle.A : corner == 1 ? triangle.B : triangle.C);
                        vertices[vertex] = mapped;
                    }

                    output[corner] = mapped;
                }

                writer.AddFace(new SurfaceTriangleVertices(output[0], output[1], output[2]));
                if (assigned)
                {
                    result.SourceImages.Add(surface.SourceImages[start + index]);
                }
            }

            var previous = batch.Size;
            batch.Observe(count, System.Diagnostics.Stopwatch.GetElapsedTime(started), stage?.UnderPressure == true);
            if (previous != batch.Size)
            {
                stage?.Measure("Visibility batch", batch.Size, "triangles");
            }

            start += count;
            var message = accelerated ? "Checking triangles with Metal." : "Checking triangles against observed empty space.";
            progress?.Invoke(new("Visibility filtering", message, start, surface.Faces.Count, "triangles"));
            cancellation.ThrowIfCancellationRequested();
        }

        if (cuts == null)
        {
            return result;
        }

        // A cut must pay for its perimeter with verified free-space area.
        // Only contradicted triangles are variables. Supported neighbours
        // are locked and cannot be removed by the regularizer.
        if (!cuts.Contains(BoundaryFaceFlags.Remove))
        {
            return surface;
        }

        var topology = SurfaceTopologyBuilder.Build(surface, cancellation, scratch);
        BoundaryCut.Regularize(reader, topology, cuts, contourCost * 1000, 1, cancellation, scratch);
        return SurfaceBoundaryTrimmer.CopyRetained(surface, reader, cuts, BoundaryFaceFlags.Remove, cancellation, scratch, work);
    }
}
