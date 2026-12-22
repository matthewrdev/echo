using System.Runtime.ExceptionServices;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage;
using Echo.Storage.Pages;
using Echo.Storage.Resources;

namespace Echo.Fusion;

internal static class FusionGridBuilder
{
    public static FusionGrid Build(IReadOnlyList<DepthView> views, DenseCloudData cloud,
        Settings settings, FusionResourcePlan resources, CancellationToken cancellation, Action<string>? progress = null, WorkBuffers? work = null,
        Action<OperationProgress>? operationProgress = null, Echo.Resources.ResourceSession? stage = null, bool requireLocalSupport = false)
    {
        cancellation.ThrowIfCancellationRequested();
        var detail = settings.FusionDetailMultiplier;
        var invalidDetail = !double.IsFinite(detail) || detail < .25 || detail > 16;
        if (invalidDetail)
        {
            throw new ArgumentOutOfRangeException(nameof(detail));
        }

        if (!double.IsFinite(settings.CloudDepthTolerance) || settings.CloudDepthTolerance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(settings));
        }

        var invalidVoxelSize = !double.IsFinite(settings.FusionVoxelSize)
            || settings.FusionVoxelSize != 0 && settings.FusionVoxelSize < Settings.MinimumFusionVoxelSize;
        if (invalidVoxelSize)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "Target voxel size must be Auto or at least 2.5 cm.");
        }

        if (resources.MaximumGridSamples < 64)
        {
            throw new ArgumentOutOfRangeException(nameof(resources));
        }

        var byId = views.ToDictionary(view => view.Map.ImageId, StringComparer.Ordinal);
        var sources = cloud.ImageIds.Select(id => byId.GetValueOrDefault(id)).ToArray();
        // Automatic resolution fits the job's memory budget. Explicit spacing in
        // paged mode may use disk, but must still fit downstream record indices.
        var automatic = settings.FusionVoxelSize == 0;
        var maximumSamples = work == null || automatic ? resources.MaximumGridSamples : int.MaxValue;
        var allowCoarser = automatic || settings.FusionAllowCoarserResolution;
        if (automatic)
        {
            progress?.Invoke($"Automatic fusion will fit {maximumSamples:N0} candidate grid samples within its {resources.MemoryBudgetBytes / 1073741824.0:G4} GiB working-memory budget. Choose an explicit voxel size to control geometric detail.");
        }

        var status = new FusionPlanningProgress(operationProgress, settings.FusionIslandMode != IslandTrimMode.Off);
        stage ??= work?.Resources;
        var sampleCount = allowCoarser ? FusionGridProbe.SampleCount(cloud.Samples.Count, resources.MemoryBudgetBytes) : 0;
        var probeBytes = FusionGridProbe.MemoryBytes(sampleCount);
        using var probeMemory = probeBytes > 0 ? work?.TryReserveMemory(probeBytes) : null;
        var canProbe = probeBytes > 0 && (work == null || probeMemory != null);
        var canExpand = canProbe && cloud.Samples.Count >= sampleCount * 32
            && probeBytes * 3 <= resources.MemoryBudgetBytes / 32;
        var points = cloud.Samples as PagedList<DenseSample>;
        var workers = FusionGridPlanning.Resolve(resources, cloud.Samples.Count, stage).Workers;
        // The first two probes are exact subsets of this sequence. Keep
        // extra witnesses for a close call without rereading the file.
        var surveyCount = sampleCount * 8;
        var surveyBytes = FusionGridProbe.SurveyMemoryBytes(surveyCount, workers);
        var useSurvey = canExpand && points is { IsReadOnly: true } && surveyBytes <= resources.MemoryBudgetBytes / 32;
        using var surveyMemory = useSurvey ? work?.TryReserveMemory(surveyBytes) : null;
        var survey = surveyMemory != null && points != null
            ? new FusionGridSurvey(points, cloud.ImageIds, surveyCount, workers, cancellation, stage)
            : null;

        var footprint = FusionFootprint.Measure(views, survey?.Footprints ?? cloud, cancellation);
        var axis = FusionGridAxes.Select(survey?.Axes ?? cloud, sources, cancellation);
        var probeCloud = survey?.Rays ?? cloud;
        var requested = settings.FusionVoxelSize > 0 ? settings.FusionVoxelSize
            : Math.Max(Settings.MinimumFusionVoxelSize, footprint * .8 / Math.Sqrt(detail));
        var voxel = requested;
        // Spend the grid budget on the band where a view can establish support.
        // Keep the usual two-pixel floor and extraction halo. Integration still
        // uses the full uncertainty for interpolation and free-space evidence.
        var tolerance = requireLocalSupport
            ? FusionDepthUncertainty.LocalSupport(settings.CloudDepthTolerance)
            : settings.CloudDepthTolerance;
        var probe = canProbe ? FusionGridProbe.Sample(probeCloud, sources, tolerance, sampleCount, cancellation) : null;
        var words = FusionGridProbe.BitmapWords(maximumSamples, sampleCount);
        var bytes = words * (long)sizeof(long) + 64;
        var useBitmap = canProbe && words > 0 && bytes <= resources.MemoryBudgetBytes / 32;
        using var bitmapMemory = useBitmap ? work?.TryReserveMemory(bytes) : null;
        var bitmap = bitmapMemory != null ? new FusionHaloProbe(words) : null;
        IDisposable? expansionMemory = null;
        try
        {
            for (var pass = 0; pass < 64; pass++)
            {
                cancellation.ThrowIfCancellationRequested();
                progress?.Invoke(work == null
                    ? $"Planning fusion at {voxel:G6} m voxels within {resources.MemoryBudgetBytes / 1073741824.0:G4} GiB ({resources.MaximumGridSamples:N0} grid samples)…"
                    : $"Planning fusion at {voxel:G6} m voxels using parallel batches and sequential scratch storage…");
                var options = FusionGridPlanning.Resolve(resources, cloud.Samples.Count, stage) with
                {
                    Axis = axis
                };
                using var lease = stage?.Acquire(new Echo.Resources.ResourceRequest("Fusion coverage", cloud.Samples.Count,
                    1L << 20, options.Workers, BytesPerItem: 96, MaximumBatch: options.BatchCapacity, MinimumItemsPerWorker: 32768), cancellation);
                if (lease != null)
                {
                    options = options with
                    {
                        Workers = lease.Allocation.Workers,
                        BatchCapacity = lease.Allocation.BatchSize
                    };
                }

                progress?.Invoke($"Building fusion coverage with {options.Workers} CPU workers and bounded per-worker batches; duplicate cells are merged before integration.");
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                var exceeds = probe != null && Exceeds(probe, options);
                // After a rejected spacing, a sparse probe may miss enough
                // coverage to trigger an expensive full scan at the next one.
                // A larger subset can only reject a proven overflow. A fitting
                // grid still requires all rays at exactly the same spacing.
                var retry = pass > 0 && !exceeds;
                if (retry && canExpand)
                {
                    canExpand = false;
                    var expandedBytes = FusionGridProbe.MemoryBytes(sampleCount * 2);
                    expansionMemory = work?.TryReserveMemory(expandedBytes);
                    if (work == null || expansionMemory != null)
                    {
                        probe = FusionGridProbe.Sample(probeCloud, sources, tolerance, sampleCount * 2, cancellation, probe);
                        progress?.Invoke($"Expanded the fusion coverage check to {probe.Length:N0} rays before retrying the full scan.");
                        exceeds = Exceeds(probe, options);
                    }
                }

                var keys = exceeds ? null : FusionCandidatePlanner.Build(cloud, sources, tolerance, voxel,
                    maximumSamples, options, cancellation, work, status);
                var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
                var reason = exceeds ? "sample exceeded budget" : keys == null ? "full coverage exceeded budget" : "grid fits";
                progress?.Invoke($"Fusion planning attempt {pass + 1} at {voxel:G6} m took {elapsed.TotalSeconds:F2}s ({reason}).");
                if (keys != null)
                {
                    return new FusionGrid { PixelFootprint = footprint, RequestedVoxelSize = requested, VoxelSize = voxel, Keys = keys };
                }

                if (!allowCoarser)
                {
                    if (work != null)
                    {
                        throw new EchoException($"Fusion at the requested {requested * 100:G4} cm exceeds the supported volume limit ({maximumSamples:N0} voxels). Resolution was not reduced. Choose a larger target voxel size or enable coarser resolution before running fusion again.", 5);
                    }

                    throw new EchoException($"Fusion at the requested {requested:G6} m voxel size exceeds the {resources.MemoryBudgetBytes / 1073741824.0:G4} GiB working-memory budget ({maximumSamples:N0} grid samples). Resolution was not reduced. Increase FusionMemoryBudgetMb, choose a larger FusionVoxelSize, or explicitly enable FusionAllowCoarserResolution.", 5);
                }

                // Count actual grid samples, including the extraction halo, instead
                // of predicting triangles. Never truncate coverage to fit memory.
                // Half-octave steps retain more detail than doubling each axis,
                // which can leave most of an otherwise sufficient budget unused.
                voxel *= automatic ? Math.Sqrt(2) : 2;
                progress?.Invoke(automatic
                    ? $"Automatic fusion resolution adjusted to {voxel * 100:G4} cm to fit the working-memory budget of {maximumSamples:N0} grid samples. Set a target voxel size to choose an exact resolution."
                    : $"Requested fusion resolution does not fit. Coarser resolution is enabled: retrying at {voxel:G6} m voxels.");
            }
        }
        finally
        {
            expansionMemory?.Dispose();
        }

        throw new EchoException("Cannot fit the observed fusion volume within the available memory budget.", 5);

        bool Exceeds(PreparedFusionRay[] rays, FusionGridPlanningOptions options)
        {
            if (bitmap == null)
            {
                return FusionGridProbe.Exceeds(rays, voxel, maximumSamples, options, cancellation, work);
            }

            try
            {
                return CheckBitmap(bitmap, rays, options);
            }
            catch (AggregateException error)
            {
                ExceptionDispatchInfo.Throw(error.Flatten().InnerExceptions[0]);
                throw;
            }
        }

        bool CheckBitmap(FusionHaloProbe coverage, PreparedFusionRay[] rays, FusionGridPlanningOptions options)
        {
            var bound = coverage.Count(rays, voxel, maximumSamples, options.Workers, cancellation);
            // Spend more on evidence only near capacity. This threshold
            // controls work, never the acceptance of a resolution.
            var close = bound > maximumSamples * .55 && bound <= maximumSamples;
            if (close && !canExpand)
            {
                bound = coverage.Extend(bound, probeCloud, sources, tolerance,
                    voxel, maximumSamples, options.Workers, cancellation, survey != null);
                stage?.Measure("Extended fusion probe", 1, "passes");
            }

            stage?.Measure("Fusion coverage lower bound", bound, "cells");
            return bound > maximumSamples;
        }
    }
}
