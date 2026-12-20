using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Intrinsics;
using Echo.Compute;
using Echo.Models;
using Echo.Geometry;
using Echo.Telemetry;

namespace Echo.Depth;

internal sealed class DepthLevelEstimator
{
    private readonly IDepthCostAccelerator[] accelerators;
    private readonly IComputeService? compute;
    private readonly IPerformanceTrace? trace;
    private readonly IWorkPacing? pacing;

    public DepthLevelEstimator(IDepthCostAccelerator[] accelerators,
        IComputeService? compute,
        IPerformanceTrace? trace,
        IWorkPacing? pacing)
    {
        this.accelerators = accelerators;
        this.compute = compute;
        this.trace = trace;
        this.pacing = pacing;
    }

    public DepthMap Estimate(ProjectData project,
        Photo photo,
        CameraPose camera,
        DepthNeighbour[] neighbours,
        DepthSearchRange range,
        int levelWidth,
        DepthMap? prior,
        DepthSourceImages sources,
        int maxWorkers,
        CancellationToken cancellation,
        string levelLabel,
        Action<string>? progress,
        Action<DepthLevelMetrics>? metrics,
        Action<ProcessingExecution>? execution,
        SemanticMap? skySemantics, bool largeBatches)
    {
        trace?.Operation(new OperationProgress($"Depth preparation {levelWidth}px", "Preparing image pyramid"));
        var preparationStart = Stopwatch.GetTimestamp();
        var workers = maxWorkers > 0 ? maxWorkers : compute?.Resources?.WorkerLimit ?? Echo.Resources.ResourceSizing.Processors();
        workers = pacing?.LimitWorkers(workers) ?? workers;
        var level = PrepareLevel(photo, camera, neighbours, range, levelWidth, prior, sources, project.Settings.DepthPlanes,
            skySemantics, workers, cancellation);
        var result = level.Result;
        var width = result.Width;
        var height = result.Height;
        var margin = level.Margin;
        var options = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = maxWorkers > 0 || compute?.Resources != null
                ? workers : Math.Min(workers, Echo.Resources.ResourceSizing.Workers(height, minimumItems: 8))
        };

        var operation = prior == null ? "initial depth search" : "depth refinement and missing-depth search";
        var sampleCount = level.PlaneDepths.Length + (prior == null ? 0 : project.Settings.DepthRefinementSamples);
        var description = $"{levelLabel}, {operation}, {level.Views.Length} neighbours, up to {sampleCount} samples/pixel";
        progress?.Invoke(description);
        var levelProgress = new DepthLevelProgress(progress, description, height - 2 * margin);
        using var acceleration = OpenAcceleration(project.Settings.DepthBackend, level.Views, cancellation);
        if (acceleration.Failure != null)
        {
            progress?.Invoke($"{levelLabel}: CPU fallback: {acceleration.Failure}");
        }

        trace?.Operation(new OperationProgress($"Depth search {levelWidth}px", "Searching stereo depths"));
        var searchStart = Stopwatch.GetTimestamp();
        var globalSearches = 0;
        var rejectedSupportWindows = 0;
        var recoveredSamples = 0;
        var skippedSkyPixels = 0;
        var skippedUnsupportedPixels = 0;
        long acceleratedSearches = 0;
        long matchedSearches = 0;
        long cpuSearches = 0;
        long validatedSearches = 0;
        var validate = project.Settings.DepthBackend == "metal-validated";
        var maximumPlanes = Math.Max(level.PlaneDepths.Length, project.Settings.DepthRefinementSamples);
        var columns = Math.Max(1, width - 2 * margin);
        // Bound each worker's batch by both samples and cost-buffer size. A row
        // is the minimum unit; no hypotheses or usable pixels are discarded.
        var rowCount = Math.Max(0, height - 2 * margin);
        var rowsPerBatch = acceleration.Session == null ? 1 : DepthBatchSizing.Rows(columns, maximumPlanes,
            rowCount, options.MaxDegreeOfParallelism, compute?.MaximumBufferBytes ?? int.MaxValue, largeBatches);
        // Finish alternating rows before reading their unfiltered matches.
        // Reuse the workers' large patch, job and cost buffers across passes.
        var available = new ConcurrentStack<DepthRowScratch>();
        try
        {
            SearchRows(margin, (rowCount + 1) / 2);
            SearchRows(margin + 1, rowCount / 2);
        }
        finally
        {
            while (available.TryPop(out var scratch))
            {
                globalSearches += scratch.GlobalSearches;
                rejectedSupportWindows += scratch.RejectedSupportWindows;
                recoveredSamples += scratch.RecoveredSamples;
                skippedSkyPixels += scratch.SkippedSkyPixels;
                skippedUnsupportedPixels += scratch.SkippedUnsupportedPixels;
                acceleratedSearches += scratch.AcceleratedSearches;
                matchedSearches += scratch.MatchedSearches;
                cpuSearches += scratch.CpuSearches;
                validatedSearches += scratch.ValidatedSearches;
                scratch.Dispose();
            }
        }

        if (skippedSkyPixels > 0)
        {
            progress?.Invoke($"{levelLabel}: skipped stereo search for {skippedSkyPixels:N0} confirmed sky pixels away from the skyline");
        }

        trace?.Operation(new OperationProgress($"Depth filtering {levelWidth}px", "Filtering unsupported depths"));
        var filterStart = Stopwatch.GetTimestamp();
        progress?.Invoke($"{levelLabel}: filtering unsupported depth samples");
        var retainedSamples = DepthFilterCompute.TryFilter(compute, project.Settings.ComputeBackend, result, cancellation) ?? DepthSampleFilter.Apply(result, cancellation);
        if (trace != null)
        {
            // Validation replays accelerated searches on the CPU. Count each logical search once.
            var localSearches = acceleratedSearches + cpuSearches - validatedSearches - globalSearches;
            trace.Measurement($"Local refinement searches {levelWidth}px", localSearches, "pixels");
            trace.Measurement($"Full-range searches {levelWidth}px", globalSearches, "pixels");
            trace.Measurement($"Rejected support windows {levelWidth}px", rejectedSupportWindows, "pixels");
            trace.Measurement($"Full-range recovery before filtering {levelWidth}px", recoveredSamples, "pixels");
            trace.Measurement($"Skipped sky searches {levelWidth}px", skippedSkyPixels, "pixels");
            trace.Measurement($"Skipped unsupported searches {levelWidth}px", skippedUnsupportedPixels, "pixels");
            trace.Measurement($"Retained depth samples {levelWidth}px", retainedSamples, "pixels");
        }

        var actualBackend = acceleratedSearches == 0 ? "cpu" : cpuSearches > 0 ? "metal+cpu" : "metal";
        var precision = acceleratedSearches == 0 ? "float64 with float32 samples/output"
            : validate ? "Metal float32 candidates; CPU float64 reference with float32 samples/output"
            : "Metal float32 costs; CPU float64 selection/interpolation; float32 samples/output";
        var validation = acceleratedSearches == 0 ? "none"
            : validate ? "every search: acceptance and bitwise float32 depth/confidence; CPU correction on mismatch"
            : "cost shape/range checks; no CPU reference comparison";
        execution?.Invoke(new ProcessingExecution
        {
            Component = "stereo-depth-search",
            RequestedBackend = project.Settings.DepthBackend,
            ActualBackend = actualBackend,
            Implementation = acceleratedSearches > 0 ? acceleration.Session!.Implementation : "echo-cpu-stereo-cost; Vector128<double> when available",
            Device = acceleration.Session?.Device,
            Precision = precision,
            Validation = validation,
            OutputAuthority = validate || acceleratedSearches == 0 ? "cpu-reference" : actualBackend,
            CpuImplementation = cpuSearches == 0 ? null : Vector128.IsHardwareAccelerated ? "Vector128<double>" : "scalar",
            FallbackReason = acceleration.Failure ?? (validatedSearches > matchedSearches ? "Nonidentical Metal search results were replaced with the CPU reference." : null),
            LevelWidth = width,
            Workers = options.MaxDegreeOfParallelism,
            AcceleratedSearches = acceleratedSearches,
            MatchedSearches = matchedSearches,
            CpuSearches = cpuSearches,
            ValidatedSearches = validatedSearches,
            CorrectedSearches = validatedSearches - matchedSearches
        });
        progress?.Invoke($"{levelLabel}: {retainedSamples:N0}/{result.Depth.Length:N0} depth samples retained ({100.0 * retainedSamples / result.Depth.Length:F2}%); {globalSearches:N0} full-range searches, {recoveredSamples:N0} recovery candidates before filtering");
        metrics?.Invoke(new DepthLevelMetrics(photo.Id, width, height, level.Views.Length,
            Stopwatch.GetElapsedTime(preparationStart, searchStart).TotalSeconds,
            Stopwatch.GetElapsedTime(searchStart, filterStart).TotalSeconds,
            Stopwatch.GetElapsedTime(filterStart).TotalSeconds)
        {
            GlobalSearches = globalSearches,
            SkippedSkyPixels = skippedSkyPixels,
            SkippedUnsupportedPixels = skippedUnsupportedPixels,
            RejectedSupportWindows = rejectedSupportWindows,
            RecoveredSamples = recoveredSamples,
            RetainedSamples = retainedSamples,
            SearchNear = range.Near,
            SearchFar = range.Far,
            RangeSource = range.Source
        });

        return result;

        DepthRowScratch AcquireScratch()
        {
            return available.TryPop(out var scratch) ? scratch : new DepthRowScratch(
                project.Settings.DepthRefinementSamples, maximumPlanes, acceleration.Session == null ? 0 : checked(rowsPerBatch * columns));
        }

        void SearchRows(int firstRow, int rows)
        {
            var batches = (rows + rowsPerBatch - 1) / rowsPerBatch;
            Parallel.For(0, batches, options, AcquireScratch, (batch, _, scratch) =>
            {
                cancellation.ThrowIfCancellationRequested();
                pacing?.Checkpoint(cancellation);
                var y = firstRow + batch * rowsPerBatch * DepthSearchLevel.RowStep;
                var end = Math.Min(height - margin, y + rowsPerBatch * DepthSearchLevel.RowStep);
                DepthRowSearch.Search(level, y, end, scratch, acceleration, validate, cancellation);
                for (var row = y; row < end; row += DepthSearchLevel.RowStep)
                {
                    levelProgress.CompleteRow();
                }

                return scratch;
            }, available.Push);
        }
    }

    private DepthSearchLevel PrepareLevel(Photo photo, CameraPose camera, DepthNeighbour[] neighbours,
        DepthSearchRange range, int levelWidth, DepthMap? prior, DepthSourceImages sources, int depthPlanes,
        SemanticMap? skySemantics, int workers, CancellationToken cancellation)
    {
        var patchSpacing = Math.Min(photo.Width, levelWidth) >= 1280 ? 2 : 1;
        // Fine image detail needs the subpixel prefilter even while the matching
        // footprint remains small. Tying this to wide patches made 640–1024px
        // refinement reject otherwise consistent surfaces through resampling noise.
        var filterImages = Math.Min(photo.Width, levelWidth) >= 640;
        var images = sources.ReadLevels(photo, neighbours, levelWidth, filterImages, workers, cancellation);
        var reference = images[0];
        var width = reference.Width;
        var height = reference.Height;
        var result = new DepthMap
        {
            ImageId = photo.Id,
            Width = width,
            Height = height,
            Depth = new float[width * height],
            Confidence = new float[width * height]
        };
        var skyMask = skySemantics == null ? null : DepthSkyFilter.CreateSearchMask(skySemantics, photo.Id, width, height, cancellation);
        var near = range.Near;
        var far = range.Far;
        var focal = CameraGeometry.Focal(photo, camera) * width / photo.Width;
        var centre = new V3(camera.Centre);
        var patchRight = CameraGeometry.Rotate(camera.Rotation, new V3(patchSpacing / focal, 0, 0));
        var patchDown = CameraGeometry.Rotate(camera.Rotation, new V3(0, patchSpacing / focal, 0));
        var views = new StereoView[neighbours.Length];
        for (var index = 0; index < neighbours.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var other = neighbours[index].Camera;
            var otherPhoto = neighbours[index].Photo;
            var resized = images[index + 1];
            var inverse = neighbours[index].WorldToCamera;
            views[index] = new StereoView
            {
                Centre = new V3(other.Centre),
                Focal = CameraGeometry.Focal(otherPhoto, other) * resized.Width / otherPhoto.Width,
                Width = resized.Width,
                Height = resized.Height,
                Gray = resized.Pixels,
                WorldToCamera = inverse,
                PatchRight = CameraGeometry.Rotate(inverse, patchRight),
                PatchDown = CameraGeometry.Rotate(inverse, patchDown)
            };
        }

        if (views.Length == 0)
        {
            throw new EchoException($"No suitable stereo neighbour for {photo.Name}.", 5);
        }

        var planeDepths = new double[depthPlanes];
        for (var plane = 0; plane < planeDepths.Length; plane++)
        {
            planeDepths[plane] = 1 / (1 / near + (1 / far - 1 / near) * plane / (depthPlanes - 1));
        }

        return new DepthSearchLevel(reference, camera, centre, focal, patchSpacing, views, range, planeDepths, prior,
            skyMask, result);
    }

    private DepthAccelerationState OpenAcceleration(string backend, StereoView[] views, CancellationToken cancellation)
    {
        if (backend == "cpu")
        {
            return new DepthAccelerationState(null, null);
        }

        if (backend is not ("auto" or "metal" or "metal-validated"))
        {
            throw new EchoException("Unknown depth backend: " + backend, 2);
        }

        var accelerator = accelerators.SingleOrDefault(candidate => candidate.Backend == "metal");
        if (accelerator == null)
        {
            return new DepthAccelerationState(null, "Metal module is not installed.");
        }

        try
        {
            return new DepthAccelerationState(accelerator.Open(views, cancellation), null);
        }
        catch (DepthAccelerationException error)
        {
            return new DepthAccelerationState(null, error.Message);
        }
    }
}
