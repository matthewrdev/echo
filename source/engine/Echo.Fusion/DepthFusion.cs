using Echo.Compute;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Fusion;

public sealed class DepthFusion : IDepthFusion
{
    private readonly IComputeService? compute;

    public DepthFusion(IComputeService? compute = null)
    {
        this.compute = compute;
    }

    /// <summary>Integrates aligned depth observations into a sparse signed-distance volume in bounded batches.</summary>
    /// <remarks>Uses truncated distances with Echo-specific uncertainty and free-space weights.</remarks>
    /// <seealso href="https://graphics.stanford.edu/papers/volrange/">Curless and Levoy (1996), weighted signed-distance fusion</seealso>
    public FusedVolume Fuse(ProjectData project,
        ReconstructionScene scene,
        IReadOnlyList<DepthMap> maps,
        DenseCloudData cloud,
        FusionResourcePlan resources,
        CancellationToken cancellation, Action<string>? progress = null, WorkBuffers? work = null, IFusionChunkStore? chunks = null, Action<OperationProgress>? operationProgress = null, Action<FusionPreview>? preview = null, IFusionGridStore? grids = null, Func<bool>? previewRequested = null,
        bool requireLocalSupport = false)
    {
        var photos = new Dictionary<string, Photo>(project.Images.Count, StringComparer.Ordinal);
        var cameras = new Dictionary<string, CameraPose>(scene.Cameras.Count, StringComparer.Ordinal);
        foreach (var photo in project.Images)
        {
            photos.Add(photo.Id, photo);
        }

        foreach (var camera in scene.Cameras)
        {
            cameras.Add(camera.ImageId, camera);
        }

        var crop = new RegionCropFilter(project.Settings.ExclusionRegions, project.Settings.GpsPolygons, scene.Origin);
        var views = new DepthView[maps.Count];
        for (var index = 0; index < maps.Count; index++)
        {
            var source = maps[index];
            var map = DepthExclusions.Apply(photos[source.ImageId], cameras[source.ImageId], source, crop);
            views[index] = new DepthView(photos[map.ImageId], cameras[map.ImageId], map);
        }

        var original = cloud;
        cloud = FusionExclusions.Filter(cloud, crop, cancellation, work);
        // A boundary trim can remove a sparse fringe while keeping almost
        // every measured point. Reinvesting the freed cells in a finer grid
        // then makes the remaining surface much more expensive to mesh.
        // Keep the original lattice for these trims only. Depth observations
        // and emitted voxels still pass through the crop independently.
        var planningCloud = FusionExclusions.PreserveGrid(project.Settings, original.Samples.Count, cloud.Samples.Count)
            ? original : cloud;
        FusionGrid BuildGrid() => FusionGridBuilder.Build(views, planningCloud, project.Settings, resources, cancellation,
            progress, work, operationProgress, compute?.Resources, requireLocalSupport);
        var grid = grids?.ReadOrBuild(BuildGrid) ?? BuildGrid();
        progress?.Invoke($"Fusion resolution: requested {grid.RequestedVoxelSize:G6} m; using {grid.VoxelSize:G6} m across {grid.Keys.Count:N0} grid samples.");
        var voxel = grid.VoxelSize;
        var keys = grid.Keys;
        var result = new FusedVolume
        {
            Samples = work?.List(new VolumeRecordCodec()) ?? [],
            VoxelSize = voxel,
            InputSamples = cloud.InputSamples,
            ConsistentSamples = cloud.Samples.Count,
            Resolution = new FusionResolutionReport
            {
                PixelFootprint = grid.PixelFootprint,
                RequestedVoxelSize = grid.RequestedVoxelSize,
                MemoryBudgetBytes = resources.MemoryBudgetBytes,
                MaximumGridSamples = resources.MaximumGridSamples,
                CandidateSamples = keys.Count,
                MemoryLimited = voxel > grid.RequestedVoxelSize * 1.001 && !resources.WorkloadLimited,
                WorkloadLimited = voxel > grid.RequestedVoxelSize * 1.001 && resources.WorkloadLimited
            }
        };
        var cleanup = project.Settings.FusionIslandMode != IslandTrimMode.Off;
        var plan = FusionIntegrationPlanning.Resolve(resources.MemoryBudgetBytes, compute?.MemoryBudgetBytes ?? 0,
            keys.Count, views.Sum(view => (long)view.Map.SampleCount), views.Max(view => view.Map.SampleCount),
            compute?.MaximumBufferBytes ?? int.MaxValue);
        var backend = plan.SelectBackend(project.Settings.ComputeBackend);
        var usesTiles = plan.ResidentDepthCount == 0 || backend == ComputeBackend.Cpu || compute == null;
        compute?.Resources?.Measure("Fusion batch", plan.BatchCapacity, "cells");
        compute?.Resources?.Measure(usesTiles ? "Fusion tiled" : "Fusion resident", plan.ResidentDepthCount * sizeof(float), "bytes");
        var masks = usesTiles ? views.Select(view => view.Map.Samples).OfType<ExcludedDepthSamples>().ToArray() : [];
        var maskBytes = masks.Sum(mask => mask.MaskBytes);
        var canFitMasks = maskBytes > 0 && maskBytes <= resources.MemoryBudgetBytes / 8;
        using var maskMemory = canFitMasks ? work?.TryReserveMemory(maskBytes) : null;
        FusionBatchIntegrator PrepareIntegrator()
        {
            if (canFitMasks && (work == null || maskMemory != null))
            {
                operationProgress?.Invoke(FusionProgressPlan.Create(FusionPhase.DepthPreparation, cleanup,
                    "Preparing crop masks for depth tiles…", 0, views.Length, "depth maps"));
                Parallel.ForEach(masks, new ParallelOptions { CancellationToken = cancellation },
                    mask => mask.PrepareMask(cancellation));
            }

            operationProgress?.Invoke(FusionProgressPlan.Create(FusionPhase.DepthPreparation, cleanup,
                "Preparing depth maps for integration…", 0, views.Length, "depth maps"));
            var integrator = new FusionBatchIntegrator(views, voxel, project.Settings.CloudDepthTolerance, plan,
                compute, backend, cancellation, progress,
                (done, total) => operationProgress?.Invoke(FusionProgressPlan.Create(FusionPhase.DepthPreparation,
                    cleanup, $"Loading resident depth maps: {done:N0}/{total:N0}", done, total, "depth maps")), requireLocalSupport);
            operationProgress?.Invoke(FusionProgressPlan.Create(FusionPhase.DepthPreparation, cleanup,
                "Depth integration ready.", views.Length, views.Length, "depth maps"));
            return integrator;
        }
        var previewSamples = preview == null ? null : new FusionPreviewSampler();
        var appender = new FusionVolumeAppender(result.Samples, previewSamples, crop, voxel);
        long lastPreview = 0;
        var chunkCapacity = chunks == null ? plan.BatchCapacity : Math.Max(plan.BatchCapacity, plan.CheckpointCapacity);
        var supportsOverlap = chunks?.SupportsConcurrentWrites == true;
        using var overlapMemory = supportsOverlap ? work?.TryReserveMemory(chunkCapacity * 20L) : null;
        var overlap = supportsOverlap && (work == null || overlapMemory != null);
        var canPrepare = !usesTiles && plan.BatchCapacity >= 65536 && chunkCapacity > plan.BatchCapacity;
        using var preparation = canPrepare ? work?.TryReserveMemory(plan.BatchCapacity * 12L + 128) : null;
        using var batches = new FusionChunkIntegrator(PrepareIntegrator, keys.OpenReader(),
            chunkCapacity, cancellation, doubleBuffered: overlap, prepareAhead: preparation != null);
        using var pipeline = overlap ? new FusionChunkPipeline(chunks!) : null;
        var integrationProgress = new FusionPlanningProgress(update =>
        {
            if (operationProgress != null)
            {
                operationProgress(update);
            }
            else
            {
                progress?.Invoke(update.Message);
            }
        }, cleanup);
        integrationProgress.Start(FusionPhase.Integration, keys.Count, "grid samples");
        for (long first = 0; first < keys.Count; first += batches.Capacity)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = (int)Math.Min(batches.Capacity, keys.Count - first);
            var generated = false;
            IList<VolumeSample> Integrate()
            {
                generated = true;
                return batches.Integrate(count, done => integrationProgress.Advance(first + done));
            }
            var completed = pipeline?.ReadOrBuild(first, count, Integrate)
                ?? chunks?.ReadOrBuild(first, count, Integrate) ?? Integrate();
            if (!generated)
            {
                batches.Skip(count);
            }

            appender.Append(completed);
            var previewDue = preview != null && Environment.TickCount64 - lastPreview >= 3000;
            if (previewDue && (previewRequested?.Invoke() ?? true))
            {
                preview!(previewSamples!.Snapshot(result));
                lastPreview = Environment.TickCount64;
            }

            integrationProgress.Advance(first + count);
        }

        pipeline?.Dispose();
        progress?.Invoke($"Integrated {keys.Count:N0} grid samples; {result.Samples.Count:N0} retained.");
        if (result.Samples.Count < 100)
        {
            throw new EchoException("Too little jointly observed volume to reconstruct a surface.", 5);
        }

        return result;
    }
}
