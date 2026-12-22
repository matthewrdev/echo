using System.Buffers;
using Echo.Compute;
using Echo.Geometry;
using Echo.Models;

namespace Echo.Fusion;

internal sealed class FusionBatchIntegrator : IDisposable
{
    private readonly IReadOnlyList<DepthView> views;
    private readonly Echo.Resources.ResourceSession? resources;
    private readonly V3 origin;
    private readonly double tolerance;
    private readonly bool requireLocalSupport;
    private readonly double voxel;
    private readonly CancellationToken cancellation;
    private readonly ComputeBackend backend;
    private readonly FusionDepthTiles tiles;
    private FusionAccumulator[]? accumulators;
    private VolumeSample[]? standalone;
    private readonly Action<string>? progress;
    private IComputeSession? session;
    private FusionCompute? gpu;
    private bool disposed;

    public FusionBatchIntegrator(IReadOnlyList<DepthView> views, double voxel, double tolerance, FusionIntegrationPlan plan,
        IComputeService? compute, ComputeBackend backend, CancellationToken cancellation, Action<string>? progress = null, Action<int, int>? preparationProgress = null,
        bool requireLocalSupport = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(plan.BatchCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(plan.DepthCapacity, 4);
        resources = compute?.Resources;
        this.views = views;
        this.voxel = voxel;
        this.tolerance = tolerance;
        this.requireLocalSupport = requireLocalSupport;
        this.backend = backend;
        this.cancellation = cancellation;
        this.progress = progress;
        origin = views.Count == 0 ? default : views[0].Centre;
        Capacity = plan.BatchCapacity;
        Cells = ArrayPool<Grid>.Shared.Rent(Capacity);
        tiles = new FusionDepthTiles(plan.DepthCapacity, cancellation);
        try
        {
            OpenCompute(compute, plan, preparationProgress);
            progress?.Invoke(gpu != null
            ? $"Integrating with Metal using {(gpu.HasResidentDepths ? "resident depth maps" : "bounded depth tiles")} and batches of up to {Capacity:N0} grid samples."
            : $"Integrating on CPU using bounded depth tiles and batches of up to {Capacity:N0} grid samples.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OpenCompute(IComputeService? compute, FusionIntegrationPlan plan, Action<int, int>? preparationProgress)
    {
        if (compute == null && backend == ComputeBackend.Metal)
        {
            throw new ComputeException("Metal processing was requested but no compute service is available.");
        }

        if (compute != null && backend != ComputeBackend.Cpu)
        {
            try
            {
                session = compute.Open(backend, cancellation);
                if (session != null)
                {
                    gpu = new FusionCompute(session, plan, views.Count);
                    if (plan.ResidentDepthCount > 0)
                    {
                        var capacity = (int)Math.Min(262144, plan.ResidentDepthCount);
                        var staging = ArrayPool<float>.Shared.Rent(capacity);
                        try
                        {
                            var workers = resources?.WorkerLimit ?? Echo.Resources.ResourceSizing.Processors();
                            gpu.LoadResidentDepths(views, staging.AsMemory(0, capacity), workers, cancellation, preparationProgress);
                        }
                        finally
                        {
                            ArrayPool<float>.Shared.Return(staging);
                        }
                    }
                }
            }
            catch (ComputeException) when (plan.ResidentDepthCount > 0 && session != null)
            {
                // The native device can have a smaller working set than the
                // run planner. Retry with bounded Metal tiles before CPU fallback.
                gpu?.Dispose();
                gpu = null;
                session.Dispose();
                session = null;
                cancellation.ThrowIfCancellationRequested();
                resources?.Measure("Fusion resident to tiled", 1, "fallbacks");
                progress?.Invoke("Resident depth storage unavailable. Streaming bounded depth tiles.");
                OpenCompute(compute, plan with
                {
                    ResidentDepthCount = 0
                }, preparationProgress);
            }
            catch (ComputeException) when (backend == ComputeBackend.Auto)
            {
                gpu?.Dispose();
                gpu = null;
                session?.Dispose();
                session = null;
            }
            catch
            {
                session?.Dispose();
                throw;
            }
        }
    }

    public int Capacity
    {
        get;
    }
    public Grid[] Cells
    {
        get;
    }

    public ArraySegment<VolumeSample> Integrate(int count)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        standalone ??= ArrayPool<VolumeSample>.Shared.Rent(Capacity);
        var retained = Integrate(count, standalone);
        return new ArraySegment<VolumeSample>(standalone, 0, retained);
    }

    public FusionBounds Measure(ReadOnlySpan<Grid> cells) => FusionBoundsBuilder.Measure(cells, voxel);

    public int Integrate(int count, Span<VolumeSample> output)
        => Integrate(Cells, count, output, null);

    public int Integrate(Grid[] cells, int count, Span<VolumeSample> output, FusionBounds? prepared)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThan(output.Length, count);
        if (count < 1 || count > Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        cancellation.ThrowIfCancellationRequested();
        var bounds = prepared ?? Measure(cells.AsSpan(0, count));
        if (gpu != null)
        {
            try
            {
                gpu.Begin(cells.AsSpan(0, count), voxel, origin, tolerance, requireLocalSupport);
                if (gpu.HasResidentDepths)
                {
                    gpu.AddResident(bounds, origin, count);
                }
                else
                {
                    tiles.Start(views, bounds, origin);
                    while (tiles.LoadNext())
                    {
                        gpu.Add(tiles, origin, count);
                    }
                }

                return gpu.Finish(cells.AsSpan(0, count), output, cancellation);
            }
            catch (ComputeException) when (backend == ComputeBackend.Auto)
            {
                gpu.Dispose();
                gpu = null;
                session!.Dispose();
                session = null;
                resources?.Measure("Fusion Metal to CPU", 1, "fallbacks");
                progress?.Invoke("Metal integration could not continue. Repeating the unfinished batch on CPU.");
            }
        }

        var cpuAccumulators = accumulators ??= ArrayPool<FusionAccumulator>.Shared.Rent(Capacity);
        cpuAccumulators.AsSpan(0, count).Clear();
        tiles.Start(views, bounds, origin);
        while (tiles.LoadNext())
        {
            Parallel.For(0, (count + 1023) / 1024, new ParallelOptions
            {
                CancellationToken = cancellation,
                MaxDegreeOfParallelism = resources?.WorkerLimit ?? Echo.Resources.ResourceSizing.Processors()
            }, block =>
            {
                var first = block * 1024;
                var length = Math.Min(count - first, 1024);
                FusionCpuBlockIntegrator.Integrate(cells.AsSpan(first, length), cpuAccumulators.AsSpan(first, length),
                    tiles.Windows.AsSpan(0, tiles.Count), tiles.Depths, voxel, tolerance, origin, requireLocalSupport);
            });
        }

        var retained = 0;
        for (var index = 0; index < count; index++)
        {
            var value = cpuAccumulators[index];
            if (value.Support >= 2)
            {
                var key = cells[index];
                output[retained++] = new VolumeSample
                {
                    X = key.X,
                    Y = key.Y,
                    Z = key.Z,
                    Distance = (float)(value.Sum / value.Weight),
                    Views = value.Support
                };
            }
        }

        return retained;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        try
        {
            gpu?.Dispose();
            session?.Dispose();
        }
        finally
        {
            tiles.Dispose();
            ArrayPool<Grid>.Shared.Return(Cells);
            if (standalone != null)
            {
                ArrayPool<VolumeSample>.Shared.Return(standalone);
            }

            if (accumulators != null)
            {
                ArrayPool<FusionAccumulator>.Shared.Return(accumulators);
            }
        }
    }
}
