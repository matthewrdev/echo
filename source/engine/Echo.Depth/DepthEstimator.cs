using System.Buffers;
using System.Numerics;
using System.Diagnostics;
using System.Runtime.Intrinsics;
using Echo.Models;
using Echo.Compute;
using Echo.Telemetry;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Projects;

namespace Echo.Depth;

public sealed class DepthEstimator : IDepthEstimator
{
    private readonly IRasterImageService rasterImageService;
    private readonly IDepthCostAccelerator[] accelerators;
    private readonly IComputeService? compute;
    private readonly IPerformanceTrace? trace;
    private readonly IWorkPacing? pacing;

    public DepthEstimator(IRasterImageService rasterImageService, IEnumerable<IDepthCostAccelerator> accelerators, IComputeService? compute = null, IPerformanceTrace? trace = null, IWorkPacing? pacing = null)
    {
        this.pacing = pacing;
        this.rasterImageService = rasterImageService;
        this.accelerators = accelerators.ToArray();
        this.compute = compute;
        this.trace = trace;
    }

    /// <summary>Estimates one camera depth map with coarse-to-fine hypothesis search and support filtering.</summary>
    public DepthMap Estimate(IProjectPaths store,
        ProjectData project,
        ReconstructionScene scene,
        CameraPose camera,
        CancellationToken cancellation,
        int maxWorkers = 0,
        Action<string>? progress = null,
        Action<DepthLevelMetrics>? metrics = null,
        Action<ProcessingExecution>? execution = null,
        SubjectDistancePlan? subjectDistance = null,
        DepthDecodedImageCache? decodedImages = null,
        SemanticMap? skySemantics = null,
        DepthSceneEvidence? sceneEvidence = null,
        bool largeBatches = false)
    {
        trace?.Operation(new OperationProgress("Depth range and neighbours", "Planning depth search"));
        var photo = FindPhoto(project.Images, camera.ImageId);
        subjectDistance ??= SubjectDistancePlanner.Estimate(project, scene, cancellation);
        var range = SubjectDistanceFilter.Limit(DepthRangeEstimator.Estimate(project, scene, photo, camera, cancellation, subjectDistance.MaximumDistance, sceneEvidence), subjectDistance);
        progress?.Invoke($"Depth range {range.Near:F2}–{range.Far:F2} ({range.Source}, {range.SampleCount:N0} scene samples; metres when georeferenced)");
        if (range.RejectedObservations > 0)
        {
            progress?.Invoke($"Depth range excluded {range.RejectedObservations:N0} sparse points with missing cameras, invalid geometry or less than 0.5° triangulation parallax");
        }

        if (range.SubjectDistanceRejectedObservations > 0)
        {
            progress?.Invoke($"Subject distance excluded {range.SubjectDistanceRejectedObservations:N0} distant sparse observations before depth range selection.");
        }

        if (range.OutsideSubjectRange)
        {
            progress?.Invoke("Explicit near/far bounds lie beyond the subject distance limit; retaining the photo with an empty depth map.");
            var emptyWidth = Math.Min(photo.Width, project.Settings.DepthWidth);
            var emptyHeight = Math.Max(1, (int)Math.Round(photo.Height * (double)emptyWidth / photo.Width));
            return new DepthMap
            {
                ImageId = photo.Id,
                Width = emptyWidth,
                Height = emptyHeight,
                Depth = new float[checked(emptyWidth * emptyHeight)],
                Confidence = new float[checked(emptyWidth * emptyHeight)]
            };
        }

        var coverage = new DepthCoverageGrid(scene, photo, camera, range, cancellation, sceneEvidence);
        CameraPose[] selected = [];
        var maximumNeighbours = DepthNeighbourSelector.MaximumNeighbours(project.Settings.DepthNeighbours, scene.Cameras.Count);
        using var sources = new DepthSourceImages(rasterImageService, store, maximumNeighbours + 1, decodedImages);
        DepthMap? prior = null;
        var width = Math.Min(160, project.Settings.DepthWidth);
        var levelCount = 1;
        for (var levelWidth = width; levelWidth < project.Settings.DepthWidth; levelWidth = Math.Min(levelWidth * 2, project.Settings.DepthWidth))
        {
            levelCount++;
        }

        var level = 0;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var label = $"level {++level}/{levelCount}, {width}px";
            trace?.Operation(new OperationProgress($"Depth neighbours {width}px", "Selecting overlapping photographs"));
            selected = DepthNeighbourSelector.Select(project, scene, camera, range, project.Settings.DepthNeighbours,
                cancellation, prior, selected, coverage);
            var neighbours = selected.Select(other => new DepthNeighbour(other, FindPhoto(project.Images, other.ImageId),
                CameraGeometry.Transpose(other.Rotation))).ToArray();
            progress?.Invoke($"{label}: overlap-selected {selected.Length}/{maximumNeighbours} neighbours: {string.Join(", ", neighbours.Select(item => item.Photo.Name))}");
            progress?.Invoke($"{label}: loading reference and neighbouring images");
            try
            {
                prior = EstimateLevel(project, photo, camera, neighbours, range, width, prior, sources, maxWorkers, cancellation, label, progress, metrics, execution,
                    width == project.Settings.DepthWidth && project.Settings.DepthSuppressSky ? skySemantics : null, largeBatches);
            }
            finally
            {
                // Every row worker has finished before EstimateLevel returns or
                // throws. Only then may another image reuse these grayscale arrays.
                sources.ReleaseLevel();
            }

            if (width == project.Settings.DepthWidth)
            {
                SubjectDistanceFilter.Apply(prior, subjectDistance, cancellation);
                return prior;
            }

            width = Math.Min(width * 2, project.Settings.DepthWidth);
        }
    }

    private Photo FindPhoto(List<Photo> photos, string imageId)
    {
        Photo? found = null;
        foreach (var photo in photos)
        {
            if (photo.Id != imageId)
            {
                continue;
            }

            if (found != null)
            {
                throw new EchoException($"Duplicate photograph ID: {imageId}.", 5);
            }

            found = photo;
        }

        return found ?? throw new EchoException($"Missing photograph: {imageId}.", 5);
    }

    private DepthMap EstimateLevel(ProjectData project,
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
        var patchSpacing = Math.Min(photo.Width, levelWidth) >= 1280 ? 2 : 1;
        // Fine image detail needs the subpixel prefilter even while the matching
        // footprint remains small. Tying this to wide patches made 640–1024px
        // refinement reject otherwise consistent surfaces through resampling noise.
        var filterImages = Math.Min(photo.Width, levelWidth) >= 640;
        var margin = 2 * patchSpacing + 1;
        var reference = sources.ReadLevel(photo, levelWidth, filterImages, cancellation);
        var gray = reference.Pixels;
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
            var resized = sources.ReadLevel(otherPhoto, levelWidth, filterImages, cancellation);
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

        var planeDepths = new double[project.Settings.DepthPlanes];
        for (var plane = 0; plane < planeDepths.Length; plane++)
        {
            planeDepths[plane] = 1 / (1 / near + (1 / far - 1 / near) * plane / (project.Settings.DepthPlanes - 1));
        }

        var options = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = maxWorkers > 0 ? maxWorkers : compute?.Resources?.WorkerLimit ?? Echo.Resources.ResourceSizing.Workers(reference.Height, minimumItems: 8)
        };
        if (pacing != null)
        {
            options.MaxDegreeOfParallelism = pacing.LimitWorkers(options.MaxDegreeOfParallelism);
        }

        var operation = prior == null ? "initial depth search" : "depth refinement and missing-depth search";
        var sampleCount = planeDepths.Length + (prior == null ? 0 : project.Settings.DepthRefinementSamples);
        var description = $"{levelLabel}, {operation}, {views.Length} neighbours, up to {sampleCount} samples/pixel";
        progress?.Invoke(description);
        var levelProgress = new DepthLevelProgress(progress, description, height - 2 * margin);
        using var acceleration = OpenAcceleration(project.Settings.DepthBackend, views, cancellation);
        if (acceleration.Failure != null)
        {
            progress?.Invoke($"{levelLabel}: CPU fallback: {acceleration.Failure}");
        }

        trace?.Operation(new OperationProgress($"Depth search {levelWidth}px", "Searching stereo depths"));
        var searchStart = Stopwatch.GetTimestamp();
        var globalSearches = 0;
        var recoveredSamples = 0;
        var skippedSkyPixels = 0;
        long acceleratedSearches = 0;
        long matchedSearches = 0;
        long cpuSearches = 0;
        long validatedSearches = 0;
        var validate = project.Settings.DepthBackend == "metal-validated";
        var maximumPlanes = Math.Max(planeDepths.Length, project.Settings.DepthRefinementSamples);
        var columns = Math.Max(1, width - 2 * margin);
        // Bound each worker's batch by both samples and cost-buffer size. A row
        // is the minimum unit; no hypotheses or usable pixels are discarded.
        var rowCount = Math.Max(0, height - 2 * margin);
        var rowsPerBatch = acceleration.Session == null ? 1 : DepthBatchSizing.Rows(columns, maximumPlanes,
            rowCount, options.MaxDegreeOfParallelism, compute?.MaximumBufferBytes ?? int.MaxValue, largeBatches);
        var batches = (rowCount + rowsPerBatch - 1) / rowsPerBatch;
        Parallel.For(0, batches, options,
            () => new DepthRowScratch(project.Settings.DepthRefinementSamples, maximumPlanes,
                acceleration.Session == null ? 0 : checked(rowsPerBatch * columns)),
            (batch, _, scratch) =>
        {
            cancellation.ThrowIfCancellationRequested();
            pacing?.Checkpoint(cancellation);
            var y = margin + batch * rowsPerBatch;
            if (acceleration.Session != null)
            {
                var end = Math.Min(height - margin, y + rowsPerBatch);
                SearchAcceleratedRows(y, end, gray, width, height, patchSpacing, focal, camera, centre, views, prior, near, far,
                    planeDepths, scratch, result, acceleration, skyMask, validate, cancellation);
                for (var row = y; row < end; row++)
                {
                    levelProgress.CompleteRow();
                }

                return scratch;
            }

            Span<double> patch = stackalloc double[25];
            var hypothesisBuffer = scratch.Hypotheses;
            var costBuffer = scratch.Costs;
            var rayY = (y - height * .5) / focal;
            for (var x = margin; x < width - margin; x++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (skyMask != null && skyMask[y * width + x])
                {
                    scratch.SkippedSkyPixels++;
                    continue;
                }

                var norm = NormalizePatch(gray, width, x, y, patch, patchSpacing);
                if (norm < .0008)
                {
                    continue;
                }

                var ray = CameraGeometry.Rotate(camera.Rotation, new V3((x - width * .5) / focal, rayY, 1));
                var hypotheses = hypothesisBuffer[..(prior == null ? 0 : CreateHypotheses(prior, x, y, width, height, near, far, hypothesisBuffer))];
                var selectedDepth = 0.0;
                var best = double.PositiveInfinity;
                scratch.CpuSearches += hypotheses.Length > 0 ? 1 : 0;
                var found = hypotheses.Length > 0 && SearchDepth(views, centre, ray,
                    patch, norm, hypotheses, costBuffer, false, cancellation, out selectedDepth, out best);
                if (!found)
                {
                    // A missing or rejected coarse estimate is not evidence of an empty
                    // surface. Search the full interval again with this level's image detail.
                    scratch.GlobalSearches++;
                    scratch.CpuSearches++;
                    found = SearchDepth(views, centre, ray, patch, norm,
                        planeDepths, costBuffer, true, cancellation, out selectedDepth, out best);
                    if (found && prior != null)
                    {
                        scratch.RecoveredSamples++;
                    }
                }

                if (!found)
                {
                    continue;
                }

                result.Depth[y * width + x] = (float)selectedDepth;
                result.Confidence[y * width + x] = (float)(1 - best);
            }

            levelProgress.CompleteRow();
            return scratch;
        }, scratch =>
        {
            Interlocked.Add(ref globalSearches, scratch.GlobalSearches);
            Interlocked.Add(ref recoveredSamples, scratch.RecoveredSamples);
            Interlocked.Add(ref skippedSkyPixels, scratch.SkippedSkyPixels);
            Interlocked.Add(ref acceleratedSearches, scratch.AcceleratedSearches);
            Interlocked.Add(ref matchedSearches, scratch.MatchedSearches);
            Interlocked.Add(ref cpuSearches, scratch.CpuSearches);
            Interlocked.Add(ref validatedSearches, scratch.ValidatedSearches);
            scratch.Dispose();
        });
        if (skippedSkyPixels > 0)
        {
            progress?.Invoke($"{levelLabel}: skipped stereo search for {skippedSkyPixels:N0} confirmed sky pixels away from the skyline");
        }

        trace?.Operation(new OperationProgress($"Depth filtering {levelWidth}px", "Filtering unsupported depths"));
        var filterStart = Stopwatch.GetTimestamp();
        progress?.Invoke($"{levelLabel}: filtering unsupported depth samples");
        var retainedSamples = DepthFilterCompute.TryFilter(compute, project.Settings.ComputeBackend, result, cancellation) ?? FilterUnsupportedSamples(result, cancellation);
        if (trace != null)
        {
            // Validation replays accelerated searches on the CPU. Count each logical search once.
            var localSearches = acceleratedSearches + cpuSearches - validatedSearches - globalSearches;
            trace.Measurement($"Local refinement searches {levelWidth}px", localSearches, "pixels");
            trace.Measurement($"Full-range searches {levelWidth}px", globalSearches, "pixels");
            trace.Measurement($"Full-range recovery before filtering {levelWidth}px", recoveredSamples, "pixels");
            trace.Measurement($"Skipped sky searches {levelWidth}px", skippedSkyPixels, "pixels");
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
        metrics?.Invoke(new DepthLevelMetrics(photo.Id, width, height, views.Length,
            Stopwatch.GetElapsedTime(preparationStart, searchStart).TotalSeconds,
            Stopwatch.GetElapsedTime(searchStart, filterStart).TotalSeconds,
            Stopwatch.GetElapsedTime(filterStart).TotalSeconds)
        {
            GlobalSearches = globalSearches,
            SkippedSkyPixels = skippedSkyPixels,
            RecoveredSamples = recoveredSamples,
            RetainedSamples = retainedSamples,
            SearchNear = range.Near,
            SearchFar = range.Far,
            RangeSource = range.Source
        });

        return result;
    }

    internal bool SearchDepth(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> patch,
        double norm, ReadOnlySpan<double> hypotheses, Span<double> costBuffer, bool checkAmbiguity,
        CancellationToken cancellation, out double selectedDepth, out double best)
    {
        selectedDepth = 0;
        best = double.PositiveInfinity;
        var costs = costBuffer[..hypotheses.Length];
        var bestPlane = -1;
        for (var plane = 0; plane < hypotheses.Length; plane++)
        {
            if ((plane & 31) == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            var depth = hypotheses[plane];
            if (Vector128.IsHardwareAccelerated && plane + 1 < hypotheses.Length)
            {
                var pair = StereoCostBatch.Calculate(views, centre, ray, depth, hypotheses[plane + 1], patch, norm);
                costs[plane] = pair.First;
                costs[plane + 1] = pair.Second;
                if (costs[plane] < best)
                {
                    best = costs[plane];
                    bestPlane = plane;
                }

                plane++;
            }
            else
            {
                costs[plane] = CalculateCost(views, centre + ray * depth, depth, patch, norm);
            }

            if (costs[plane] < best)
            {
                best = costs[plane];
                bestPlane = plane;
            }
        }

        return AcceptDepth(views, centre, ray, hypotheses, new DepthCostValues(costs), checkAmbiguity, bestPlane, best, out selectedDepth);
    }

    private bool SelectDepth(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> hypotheses,
        ReadOnlySpan<float> values, bool checkAmbiguity, out double selectedDepth, out double best)
    {
        var costs = new DepthCostValues(values);
        // Costs are validated before selection. Find the first occurrence to
        // preserve the original strict tie rule and the sign of the chosen zero.
        var minimum = new Vector<float>(float.PositiveInfinity);
        var plane = 0;
        for (; plane <= values.Length - Vector<float>.Count; plane += Vector<float>.Count)
        {
            minimum = Vector.Min(minimum, new Vector<float>(values[plane..]));
        }

        var lowest = float.PositiveInfinity;
        for (var lane = 0; lane < Vector<float>.Count; lane++)
        {
            lowest = Math.Min(lowest, minimum[lane]);
        }

        for (; plane < values.Length; plane++)
        {
            lowest = Math.Min(lowest, values[plane]);
        }

        var bestPlane = float.IsPositiveInfinity(lowest) ? -1 : values.IndexOf(lowest);
        best = bestPlane < 0 ? double.PositiveInfinity : values[bestPlane];

        return AcceptDepth(views, centre, ray, hypotheses, costs, checkAmbiguity, bestPlane, best, out selectedDepth);
    }

    private bool SelectSummary(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> hypotheses,
        ReadOnlySpan<float> summary, out double selectedDepth, out double best)
    {
        selectedDepth = 0;
        best = summary[2];
        if (best >= .18)
        {
            return false;
        }

        var winner = BitConverter.SingleToInt32Bits(summary[0]);
        for (var index = 4; index < summary.Length; index++)
        {
            var mask = BitConverter.SingleToUInt32Bits(summary[index]);
            while (mask != 0)
            {
                var plane = (index - 4) * 32 + BitOperations.TrailingZeroCount(mask);
                if (DistinctProjection(views, centre, ray, hypotheses[winner], hypotheses[plane]))
                {
                    return false;
                }

                mask &= mask - 1;
            }
        }

        selectedDepth = InterpolateNeighbours(hypotheses, winner, best, summary[1], summary[3]);
        return true;
    }

    private bool AcceptDepth(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> hypotheses,
        DepthCostValues costs, bool checkAmbiguity, int bestPlane, double best, out double selectedDepth)
    {
        selectedDepth = 0;
        if (bestPlane < 0 || best >= .18)
        {
            return false;
        }

        if (checkAmbiguity)
        {
            for (var plane = 0; plane < costs.Length; plane++)
            {
                var competingCost = plane != bestPlane && costs[plane] - best < .015;
                if (competingCost && DistinctProjection(views, centre, ray, hypotheses[bestPlane], hypotheses[plane]))
                {
                    return false;
                }
            }
        }

        selectedDepth = InterpolateDepth(hypotheses, costs, bestPlane, best);
        return true;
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

    private void SearchAcceleratedRows(int firstRow, int endRow, float[] gray, int width, int height, int patchSpacing, double focal,
        CameraPose camera, V3 centre, StereoView[] views, DepthMap? prior, double near, double far,
        double[] planeDepths, DepthRowScratch scratch, DepthMap result, DepthAccelerationState acceleration,
        bool[]? skyMask, bool validate, CancellationToken cancellation)
    {
        var batch = scratch.Batch!;
        batch.Reset();
        Span<double> patch = stackalloc double[25];
        var margin = 2 * patchSpacing + 1;
        for (var y = firstRow; y < endRow; y++)
        {
            var rayY = (y - height * .5) / focal;
            for (var x = margin; x < width - margin; x++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (skyMask != null && skyMask[y * width + x])
                {
                    scratch.SkippedSkyPixels++;
                    continue;
                }

                var norm = NormalizePatch(gray, width, x, y, patch, patchSpacing);
                if (norm < .0008)
                {
                    continue;
                }

                var count = prior == null ? 0 : CreateHypotheses(prior, x, y, width, height, near, far, scratch.Hypotheses);
                var ray = CameraGeometry.Rotate(camera.Rotation, new V3((x - width * .5) / focal, rayY, 1));
                var sample = batch.Sample(y * width + x, ray, norm, patch, scratch.Hypotheses[..count], planeDepths);
                (count > 0 ? batch.Local : batch.Global).Add(sample);
            }
        }

        SearchAcceleratedBatch(batch.Local, false, views, centre, result, scratch, acceleration, validate, planeDepths, cancellation);
        scratch.GlobalSearches += batch.Global.Count;
        var missing = SearchAcceleratedBatch(batch.Global, true, views, centre, result, scratch, acceleration, validate, planeDepths, cancellation);
        if (prior != null)
        {
            scratch.RecoveredSamples += batch.Global.Count - missing;
        }
    }

    private int SearchAcceleratedBatch(List<DepthSearchSample> samples, bool checkAmbiguity,
        StereoView[] views, V3 centre, DepthMap result, DepthRowScratch scratch, DepthAccelerationState acceleration,
        bool validate, double[] planeDepths, CancellationToken cancellation)
    {
        var rejected = 0;
        if (samples.Count == 0)
        {
            return rejected;
        }

        var acceleratedCosts = scratch.Batch!.Costs;
        var accelerated = CalculateAcceleratedCosts(centre, samples, acceleratedCosts, acceleration, cancellation, checkAmbiguity, out var summarized);
        var planes = samples[0].Hypotheses.Length;
        var stride = summarized ? DepthCostSummary.Stride(planes) : planes;
        for (var index = 0; index < samples.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sample = samples[index];
            bool found;
            double depth;
            double cost;
            if (!accelerated)
            {
                scratch.CpuSearches++;
                found = SearchDepth(views, centre, sample.Ray, sample.Patch.Span, sample.Norm, sample.Hypotheses.Span,
                    scratch.Costs, checkAmbiguity, cancellation, out depth, out cost);
            }
            else
            {
                var costs = acceleratedCosts.AsSpan(index * stride, stride);
                found = summarized
                    ? SelectSummary(views, centre, sample.Ray, sample.Hypotheses.Span, costs, out depth, out cost)
                    : SelectDepth(views, centre, sample.Ray, sample.Hypotheses.Span, costs, checkAmbiguity, out depth, out cost);
                scratch.AcceleratedSearches++;
                if (validate)
                {
                    var cpuFound = SearchDepth(views, centre, sample.Ray, sample.Patch.Span, sample.Norm, sample.Hypotheses.Span,
                        scratch.Costs, checkAmbiguity, cancellation, out var cpuDepth, out var cpuCost);
                    scratch.CpuSearches++;
                    scratch.ValidatedSearches++;
                    var sameValues = BitConverter.SingleToInt32Bits((float)depth) == BitConverter.SingleToInt32Bits((float)cpuDepth)
                        && BitConverter.SingleToInt32Bits((float)(1 - cost)) == BitConverter.SingleToInt32Bits((float)(1 - cpuCost));
                    if (found == cpuFound && (!found || sameValues))
                    {
                        scratch.MatchedSearches++;
                    }

                    found = cpuFound;
                    depth = cpuDepth;
                    cost = cpuCost;
                }
            }

            if (!found)
            {
                rejected++;
                if (!checkAmbiguity)
                {
                    scratch.Batch.Global.Add(sample with
                    {
                        Hypotheses = planeDepths
                    });
                }

                continue;
            }

            result.Depth[sample.PixelIndex] = (float)depth;
            result.Confidence[sample.PixelIndex] = (float)(1 - cost);
        }

        return rejected;
    }

    private bool CalculateAcceleratedCosts(V3 centre, List<DepthSearchSample> samples, float[] costs,
        DepthAccelerationState acceleration, CancellationToken cancellation, bool global, out bool summarized)
    {
        summarized = false;
        if (acceleration.Failure != null)
        {
            return false;
        }

        try
        {
            var count = global
                ? acceleration.Session!.CalculateGlobal(centre, samples, costs, cancellation, out summarized)
                : acceleration.Session!.Calculate(centre, samples, costs, cancellation);
            var planes = samples[0].Hypotheses.Length;
            var stride = summarized ? DepthCostSummary.Stride(planes) : planes;
            if (count != checked(samples.Count * stride))
            {
                throw new DepthAccelerationException("Metal returned an invalid cost count.");
            }

            if (summarized)
            {
                DepthCostSummary.Validate(costs.AsSpan(0, count), planes);
            }
            else
            {
                DepthCostValidation.ValidateCosts(costs.AsSpan(0, count));
            }

            return true;
        }
        catch (DepthAccelerationException error)
        {
            acceleration.Fail(error.Message);
            return false;
        }
    }

    internal bool DistinctProjection(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, double firstDepth, double secondDepth)
    {
        var firstPoint = centre + ray * firstDepth;
        var secondPoint = centre + ray * secondDepth;
        foreach (var view in views)
        {
            var first = CameraGeometry.Rotate(view.WorldToCamera, firstPoint - view.Centre);
            var second = CameraGeometry.Rotate(view.WorldToCamera, secondPoint - view.Centre);
            if (first.Z <= 0 || second.Z <= 0)
            {
                continue;
            }

            var dx = view.Focal * (first.X / first.Z - second.X / second.Z);
            var dy = view.Focal * (first.Y / first.Z - second.Y / second.Z);
            // Nearby samples of the same photometric minimum are not competing
            // surfaces. Compare hypotheses separated by at least one image pixel,
            // rather than by a fixed number of inverse-depth array entries.
            if (dx * dx + dy * dy >= 1)
            {
                return true;
            }
        }

        return false;
    }

    private int CreateHypotheses(DepthMap prior, int x, int y, int width, int height,
        double near, double far, Span<double> hypotheses)
    {
        var px = x * prior.Width / width;
        var py = y * prior.Height / height;
        var count = 0;
        var minimum = float.PositiveInfinity;
        var maximum = float.NegativeInfinity;
        for (var sy = Math.Max(0, py - 1); sy <= Math.Min(prior.Height - 1, py + 1); sy++)
        {
            var row = prior.Depth.AsSpan(sy * prior.Width, prior.Width);
            for (var sx = Math.Max(0, px - 1); sx <= Math.Min(prior.Width - 1, px + 1); sx++)
            {
                var depth = row[sx];
                if (depth > 0)
                {
                    count++;
                    minimum = Math.Min(minimum, depth);
                    maximum = Math.Max(maximum, depth);
                }
            }
        }

        if (count < 2)
        {
            return 0;
        }

        var localNear = Math.Max(near, minimum * .98);
        var localFar = Math.Min(far, maximum * 1.02);
        var inverseNear = 1 / localNear;
        var inverseSpan = 1 / localFar - inverseNear;
        for (var p = 0; p < hypotheses.Length; p++)
        {
            hypotheses[p] = 1 / (inverseNear + inverseSpan * p / (hypotheses.Length - 1));
        }

        return hypotheses.Length;
    }

    /// <summary>Writes a mean-centred 5-by-5 reference patch and returns its squared norm.</summary>
    internal double NormalizePatch(float[] gray, int width, int x, int y, Span<double> patch, int spacing = 1)
    {
        var n = 0;
        double mean = 0;
        for (var dy = -2; dy <= 2; dy++)
        {
            var row = (y + dy * spacing) * width;
            for (var dx = -2; dx <= 2; dx++)
            {
                patch[n] = gray[row + x + dx * spacing];
                mean += patch[n++];
            }
        }

        mean /= 25;
        double norm = 0;
        for (var i = 0; i < 25; i++)
        {
            patch[i] -= mean;
            norm += patch[i] * patch[i];
        }

        return norm;
    }

    /// <summary>Scores warped depth patches with one minus zero-mean normalized cross-correlation.</summary>
    /// <remarks>Combines the two best valid views when available; unsupported hypotheses return positive infinity.</remarks>
    /// <seealso href="https://scribblethink.org/Work/nvisionInterface/nip.html">Lewis (1995), normalized cross-correlation definition, equation (2)</seealso>
    private double CalculateCost(ReadOnlySpan<StereoView> views, V3 world, double depth, ReadOnlySpan<double> patch, double norm)
    {
        var firstView = double.PositiveInfinity;
        var secondView = firstView;
        var count = 0;
        Span<V3> columns = stackalloc V3[5];
        foreach (var view in views)
        {
            var p = CameraGeometry.Rotate(view.WorldToCamera, world - view.Centre);
            if (p.Z <= 0)
            {
                continue;
            }

            double sum = 0;
            double squared = 0;
            double dot = 0;
            var n = 0;
            var valid = true;
            var focal = view.Focal;
            var halfWidth = view.Width * .5;
            var halfHeight = view.Height * .5;
            var sampler = new GrayscaleSampler(view.Gray, view.Width, view.Height);
            for (var column = 0; column < columns.Length; column++)
            {
                columns[column] = p + view.PatchRight * ((column - 2) * depth);
            }
            // Warp a fronto-parallel reference patch into the neighbour at this depth.
            // This accounts for camera rotation and perspective within the patch.
            for (var dy = -2; dy <= 2 && valid; dy++)
            {
                var down = view.PatchDown * (dy * depth);
                for (var dx = -2; dx <= 2; dx++)
                {
                    var q = columns[dx + 2] + down;
                    var u = q.X / q.Z * focal + halfWidth;
                    var v = q.Y / q.Z * focal + halfHeight;
                    var sample = q.Z > 0 ? sampler.Sample(u, v) : float.NaN;
                    if (!float.IsFinite(sample))
                    {
                        valid = false;
                        break;
                    }

                    sum += sample;
                    squared += sample * sample;
                    dot += patch[n++] * sample;
                }
            }

            var variance = squared - sum * sum / 25;
            if (!valid || variance < .0002)
            {
                continue;
            }

            var cost = 1 - Math.Clamp(dot / Math.Sqrt(norm * variance), -1, 1);
            count++;
            if (cost < firstView)
            {
                secondView = firstView;
                firstView = cost;
            }
            else if (cost < secondView)
            {
                secondView = cost;
            }
        }

        // At least two supporting views where available; tolerate one occluded neighbour.
        return count < Math.Min(2, views.Length) ? double.PositiveInfinity : count == 1 ? firstView : (firstView + secondView) * .5;
    }

    internal double InterpolateDepth(ReadOnlySpan<double> hypotheses, ReadOnlySpan<double> costs, int bestPlane, double best)
        => InterpolateDepth(hypotheses, new DepthCostValues(costs), bestPlane, best);

    internal double InterpolateDepth(ReadOnlySpan<double> hypotheses, ReadOnlySpan<float> costs, int bestPlane, double best)
        => InterpolateDepth(hypotheses, new DepthCostValues(costs), bestPlane, best);

    private double InterpolateDepth(ReadOnlySpan<double> hypotheses, DepthCostValues costs, int bestPlane, double best)
    {
        if (bestPlane == 0 || bestPlane + 1 >= costs.Length)
        {
            return hypotheses[bestPlane];
        }

        return InterpolateNeighbours(hypotheses, bestPlane, best, costs[bestPlane - 1], costs[bestPlane + 1]);
    }

    private double InterpolateNeighbours(ReadOnlySpan<double> hypotheses, int bestPlane, double best, double left, double right)
    {
        var selectedDepth = hypotheses[bestPlane];
        if (double.IsFinite(left) && double.IsFinite(right))
        {
            var curve = left - 2 * best + right;
            if (curve > 1e-8)
            {
                var offset = Math.Clamp(.5 * (left - right) / curve, -.5, .5);
                var inverseStep = 1 / hypotheses[1] - 1 / hypotheses[0];
                selectedDepth = 1 / (1 / selectedDepth + offset * inverseStep);
            }
        }

        return selectedDepth;
    }

    internal int FilterUnsupportedSamples(DepthMap result, CancellationToken cancellation)
    {
        var width = result.Width;
        var height = result.Height;
        // Reject isolated samples and stabilise supported local patches without filling unseen pixels.
        var rawDepth = ArrayPool<float>.Shared.Rent(result.Depth.Length);
        var retained = 0;
        try
        {
            result.Depth.AsSpan().CopyTo(rawDepth);
            Span<float> support = stackalloc float[9];
            for (var y = 1; y < height - 1; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var x = 1; x < width - 1; x++)
                {
                    var index = y * width + x;
                    var depth = rawDepth[index];
                    if (depth <= 0)
                    {
                        continue;
                    }

                    var supportCount = 0;
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var other = rawDepth[(y + dy) * width + x + dx];
                            if (other > 0 && Math.Abs(other - depth) < depth * .05)
                            {
                                support[supportCount++] = other;
                            }
                        }
                    }

                    if (supportCount < 4)
                    {
                        result.Depth[index] = 0;
                        result.Confidence[index] = 0;
                    }
                    else
                    {
                        var neighbours = support[..supportCount];
                        neighbours.Sort();
                        result.Depth[index] = neighbours[supportCount / 2];
                        retained++;
                    }
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rawDepth);
        }

        return retained;
    }
}
