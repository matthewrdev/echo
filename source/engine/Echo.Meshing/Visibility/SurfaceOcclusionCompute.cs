using System.Buffers;
using Echo.Compute;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;

namespace Echo.Meshing.Visibility;

// Metal finds a bounded set of possible blockers. Double precision CPU tests
// retain endpoint and shared-edge semantics; overflowing queries use the CPU BVH.
internal sealed class SurfaceOcclusionCompute : IDisposable
{
    internal const int BatchSize = 16384;
    internal const int ResultStride = 65;
    private readonly int packet;
    private readonly Echo.Resources.ResourceSession? resources;
    private readonly IComputeSession session;
    private readonly SurfaceTriangleIndex index;
    private readonly V3 origin;
    private readonly bool ownsSession;
    private readonly ComputeBackend backend;
    private bool failed;
    private long sampledRays;
    private long fallbackRays;

    internal bool UsesCpuOnly => failed;

    internal SurfaceOcclusionCompute(IComputeSession session, SurfaceTriangleIndex index, V3 origin, bool ownsSession, ComputeBackend backend, int packet, Echo.Resources.ResourceSession? resources = null)
    {
        this.session = session;
        this.index = index;
        this.origin = origin;
        this.ownsSession = ownsSession;
        this.backend = backend;
        this.packet = packet;
        this.resources = resources;
    }

    public void Evaluate(ReadOnlySpan<SurfaceRay> rays, Span<bool> hidden, CancellationToken cancellation)
    {
        var capacity = Math.Min(packet, rays.Length);
        var jobs = ArrayPool<float>.Shared.Rent(capacity * 8);
        var matches = ArrayPool<int>.Shared.Rent(capacity * ResultStride);
        var queries = ArrayPool<SurfaceRay>.Shared.Rent(capacity);
        var results = ArrayPool<bool>.Shared.Rent(capacity);
        var parallel = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = resources?.WorkerLimit ?? Echo.Resources.ResourceSizing.Workers(capacity, minimumItems: 128)
        };
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (!rays.IsEmpty && !failed)
            {
                Submit(rays[..capacity], jobs);
            }

            for (var start = 0; start < rays.Length; start += packet)
            {
                cancellation.ThrowIfCancellationRequested();
                var count = Math.Min(packet, rays.Length - start);
                rays.Slice(start, count).CopyTo(queries);
                if (!failed)
                {
                    try
                    {
                        session.Read<int>(3, matches.AsSpan(0, count * ResultStride));
                    }
                    catch (ComputeException) when (backend == ComputeBackend.Auto)
                    {
                        failed = true;
                    }
                }

                // In Auto, stop duplicating BVH searches when most GPU queries
                // require a complete CPU retry. Explicit Metal remains opt-in.
                var useCpuForBatch = failed;
                if (!failed && backend == ComputeBackend.Auto)
                {
                    sampledRays += count;
                    for (var ray = 0; ray < count; ray++)
                    {
                        if (matches[ray * ResultStride] < 0)
                        {
                            fallbackRays++;
                        }
                    }

                    if (sampledRays >= 16384 && fallbackRays * 2 > sampledRays)
                    {
                        resources?.Measure("Occlusion CPU retries", fallbackRays, "rays");
                        failed = true;
                    }
                }

                // Readback is now in managed memory. Let Metal traverse the
                // next packet while CPU workers verify this one in double precision.
                var next = start + count;
                if (!failed && next < rays.Length)
                {
                    Submit(rays.Slice(next, Math.Min(packet, rays.Length - next)), jobs);
                }

                Parallel.For(0, count, parallel, ray =>
                {
                    var query = queries[ray];
                    var matchCount = useCpuForBatch ? -1 : matches[ray * ResultStride];
                    var blocked = matchCount < 0 && index.HasOccluder(query.Start, query.End);
                    for (var match = 0; match < matchCount && !blocked; match++)
                    {
                        var face = matches[ray * ResultStride + 1 + match];
                        blocked = SurfaceTriangleIntersection.Crosses(query.Start, query.End, index.Triangle(face));
                    }

                    results[ray] = blocked;
                });
                results.AsSpan(0, count).CopyTo(hidden[start..]);
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(jobs);
            ArrayPool<int>.Shared.Return(matches);
            ArrayPool<SurfaceRay>.Shared.Return(queries);
            ArrayPool<bool>.Shared.Return(results);
        }
    }

    private void Submit(ReadOnlySpan<SurfaceRay> rays, float[] jobs)
    {
        var count = rays.Length;
        for (var ray = 0; ray < count; ray++)
        {
            var from = rays[ray].Start - origin;
            var to = rays[ray].End - origin;
            var slot = ray * 8;
            jobs[slot] = (float)from.X;
            jobs[slot + 1] = (float)from.Y;
            jobs[slot + 2] = (float)from.Z;
            jobs[slot + 3] = 0;
            jobs[slot + 4] = (float)to.X;
            jobs[slot + 5] = (float)to.Y;
            jobs[slot + 6] = (float)to.Z;
            jobs[slot + 7] = 0;
        }

        try
        {
            session.Upload<float>(4, jobs.AsSpan(0, count * 8));
            session.Allocate(3, count * ResultStride * sizeof(int));
            session.Dispatch(ComputeKernel.SurfaceOcclusion, count, [index.Nodes.Count, ResultStride]);
            if (session is IComputeStreamingSession { SupportsStreaming: true } streaming)
            {
                streaming.Submit();
            }
        }
        catch (ComputeException) when (backend == ComputeBackend.Auto)
        {
            failed = true;
        }
    }

    public void Dispose()
    {
        if (ownsSession)
        {
            session.Dispose();
        }
    }
}
