using System.Collections.Concurrent;
using Echo.Imaging;
using Echo.Compute;
using Echo.Depth;
using Echo.Infrastructure;
using Echo.Models;
using Echo.SceneSemantics;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;

namespace Echo.Pipeline.DepthEstimation;

/// <summary>Plans per-image depth work, reuses checkpoints and coordinates optional cliff recovery.</summary>
public sealed class DepthStage : IPipelineStage
{
    private readonly IFileOperations fileOperations;
    private readonly IDepthEstimator depthEstimator;
    private readonly IDepthExecutionPlanner executionPlanner;
    private readonly ISceneSemanticArtifacts semanticArtifacts;
    private readonly ICliffRecoveryArtifacts cliffRecovery;
    private readonly IPhotographSharpnessSource sharpness;

    public DepthStage(IFileOperations fileOperations, IDepthEstimator depthEstimator, IDepthExecutionPlanner executionPlanner, ISceneSemanticArtifacts semanticArtifacts,
        ICliffRecoveryArtifacts cliffRecovery, IPhotographSharpnessSource sharpness)
    {
        this.fileOperations = fileOperations;
        this.depthEstimator = depthEstimator;
        this.executionPlanner = executionPlanner;
        this.semanticArtifacts = semanticArtifacts;
        this.cliffRecovery = cliffRecovery;
        this.sharpness = sharpness;
    }

    public string Name => "depth";
    public int Order => 3;

    public void Execute(RunContext context)
    {
        var project = context.ProcessingProject;
        var store = context.Store;
        var cancellation = context.Cancellation;
        var alignment = context.Artifact("alignment");
        var scene = context.Scene();
        var aligned = DepthSearchPlanning.AlignedPhotos(context.Images, scene);
        var photos = aligned.ToDictionary(photo => photo.Id, StringComparer.Ordinal);
        context.SubjectDistances = SubjectDistancePlanner.Plan(project, scene, cancellation);
        var subjectDistance = context.SubjectDistances.Stereo;
        var subjectDescription = subjectDistance.MaximumDistance.HasValue
            ? $"Subject distance limit: {subjectDistance.MaximumDistance:F2}; {subjectDistance.Source}; capture extent {subjectDistance.CaptureExtent:F2}, foreground depth {subjectDistance.ForegroundDepth:F2}, {subjectDistance.EvidenceCameras} evidence cameras (metres when georeferenced)."
            : $"Subject distance: {subjectDistance.Source}.";
        context.ReportProgress(Name, subjectDescription);
        var needsSemantics = SemanticRequirements.ForDepth(project.Settings, context.Run.Target);
        var steps = new List<string>();
        if (needsSemantics)
        {
            var skyOnly = new SemanticInferencePlan(project.Settings).Model == SemanticModelKind.Sky;
            steps.Add(skyOnly ? "Mask sky" : "Classify sky, rock and vegetation");
        }

        steps.Add("Estimate stereo depth");
        if (project.Settings.RecoverCliffDepth)
        {
            steps.Add("Recover missing cliff detail");
        }

        steps.Add("Save depth result");
        var stepNames = steps.ToArray();
        var stepIndex = 0;
        if (needsSemantics)
        {
            context.BeginStep(Name, stepNames, stepIndex++, aligned.Count);
        }

        var plan = executionPlanner.Plan(project.Settings, aligned, context.WorkingMemoryBytes, context.Resources.DepthMemoryBudgetMb);
        var cacheBytes = plan.DecodedImageCacheBytes;
        using var evidenceWork = context.Work?.CreateScope(preferResident: true);
        var prepareEvidence = evidenceWork != null || (long)scene.Points.Count * 32 <= cacheBytes / 2;
        DepthSceneEvidence? evidence;
        using (context.Trace.Begin("Prepare sparse depth evidence", PerformanceSpanKind.Operation, PerformanceBackend.Cpu, Name))
        {
            evidence = prepareEvidence ? new DepthSceneEvidence(scene, cancellation, evidenceWork) : null;
        }

        var evidenceBytes = evidenceWork == null ? evidence?.StorageBytes ?? 0 : 0;
        using var decodedImages = CreateImageCache(context, aligned, cacheBytes - evidenceBytes);

        // Estimate only when a fresh classification is ready. Publication still goes
        // through the ordinary checkpoint path with the complete semantics fingerprint.
        var workersPerImage = plan.WorkersPerImage;
        using var window = needsSemantics
            ? DepthSearchPlanning.TryCreate(context, scene, aligned, plan, (camera, mask, executions, token) =>
                depthEstimator.Estimate(store, project, scene, camera, token, workersPerImage,
                    execution: executions.Add, subjectDistance: subjectDistance, decodedImages: decodedImages,
                    skySemantics: mask, sceneEvidence: evidence, largeBatches: plan.LargeBatches))
            : null;
        var sourceMaps = needsSemantics
            ? semanticArtifacts.Build(context, aligned, onClassified: window == null ? null : window.Offer, scene: scene)
            : new Dictionary<string, SemanticMap>();
        window?.Finish();
        using var planes = new SemanticPlaneLease(sourceMaps, context.Work, cancellation,
            rock: project.Settings.RecoverCliffDepth, includeSky: project.Settings.DepthSuppressSky);
        var semantics = planes.Maps;
        context.BeginStep(Name, stepNames, stepIndex++, scene.Cameras.Count);
        using var lease = context.Allocation?.Acquire(new Echo.Resources.ResourceRequest("Stereo depth",
            plan.ConcurrentImages, plan.EstimatedBytesPerImage, plan.ConcurrentImages, plan.WorkersPerImage,
            SharedBytes: cacheBytes), cancellation);
        if (lease != null)
        {
            plan = plan with
            {
                ConcurrentImages = lease.Allocation.Workers
            };
        }

        var depthUnits = new string[scene.Cameras.Count];
        using var previews = context.Headless ? null : new ImagePreviewJournal(context, Name);
        var completed = 0;
        var progressGate = new object();
        // Version adaptive overlap selection, stronger fine-image prefiltering and sky filtering. Direct Metal
        // stays separate; CPU and fully validated Metal share a numerical contract.
        var algorithmVersion = project.Settings.DepthBackend is "auto" or "metal" ? "echo-depth-pyramid13-metal-overlap1-sky1-subject2" : "echo-depth-pyramid13-cpu-overlap1-sky1-subject2";
        var budgetMode = context.Resources.DepthMemoryBudgetMb == 0 ? "automatic" : "manual";
        context.ReportProgress(Name, $"Depth: {plan.ConcurrentImages} images concurrently, {plan.WorkersPerImage} CPU workers per image; estimated {plan.EstimatedBytesPerImage / 1024 / 1024:N0} MB per job; {budgetMode} memory budget {plan.MemoryBudgetBytes / 1024 / 1024:N0} MB.", 0, scene.Cameras.Count);
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = plan.ConcurrentImages };
        var progressData = context.Data;
        Parallel.For(0, scene.Cameras.Count, options, index =>
        {
            var camera = scene.Cameras[index];
            var photo = photos[camera.ImageId];
            var inputs = new Dictionary<string, object?>
            {
                ["alignment"] = alignment,
                ["imageId"] = camera.ImageId,
                ["computeBackend"] = project.Settings.ComputeBackend,
                ["computeImplementation"] = context.ComputeImplementation(ComputeOperation.Depth),
                ["depthSuppressSky"] = project.Settings.DepthSuppressSky,
                ["skySemantics"] = project.Settings.DepthSuppressSky ? context.Artifact("semantics") : null,
                ["depthWidth"] = project.Settings.DepthWidth,
                ["depthPlanes"] = project.Settings.DepthPlanes,
                ["depthRefinementSamples"] = project.Settings.DepthRefinementSamples,
                ["depthNeighbours"] = project.Settings.DepthNeighbours,
                ["depthRangeAutomatic"] = project.Settings.DepthRangeAutomatic,
                ["depthNear"] = project.Settings.DepthNear,
                ["depthFar"] = project.Settings.DepthFar,
                ["subjectDistance"] = subjectDistance
            };
            DepthMap? detected = null;
            int? filteredCount = null;
            var processing = new ProcessingMetadata
            {
                MemoryBudgetBytes = plan.MemoryBudgetBytes,
                ConcurrentImages = plan.ConcurrentImages,
                SourceArtifacts = [alignment]
            };
            if (project.Settings.DepthSuppressSky)
            {
                processing.SourceArtifacts.Add(context.Artifact("semantics"));
            }

            var depth = context.Build("depth-image", inputs, directory =>
            {
                var map = window?.Take(camera.ImageId, processing.Executions)
                    ?? depthEstimator.Estimate(store, project, scene, camera, cancellation, plan.WorkersPerImage, message =>
                    {
                        lock (progressGate)
                        {
                            context.ReportProgress(Name, $"Image {index + 1}/{scene.Cameras.Count} · {photo.Name} · {message}", completed, scene.Cameras.Count);
                        }
                    }, execution: processing.Executions.Add, subjectDistance: subjectDistance, decodedImages: decodedImages,
                        skySemantics: project.Settings.DepthSuppressSky ? semantics[camera.ImageId] : null, sceneEvidence: evidence, largeBatches: plan.LargeBatches);
                if (project.Settings.DepthSuppressSky)
                {
                    var removed = DepthSkyFilter.Apply(map, semantics[camera.ImageId], cancellation, out var retained);
                    filteredCount = retained;
                    lock (progressGate)
                    {
                        context.ReportProgress(Name, $"{photo.Name} · Removed {removed:N0} sky depth samples", completed, scene.Cameras.Count);
                    }
                }

                detected = map;
                cancellation.ThrowIfCancellationRequested();
                lock (progressGate)
                {
                    context.ReportProgress(Name, $"Image {index + 1}/{scene.Cameras.Count} · {photo.Name} · saving depth and confidence maps", completed, scene.Cameras.Count);
                }

                using var saving = context.Trace.Begin("Save depth maps", PerformanceSpanKind.Transfer, PerformanceBackend.Cpu, Name);
                fileOperations.AtomicData(Path.Combine(directory, "depth.json"), map, cancellation);
            }, () => processing, algorithmVersion);
            depthUnits[index] = depth;
            var reused = detected == null;
            var savedMap = detected ?? progressData.Read<DepthMap>(store.PathFor(depth + "/depth.json"));
            var validSamples = filteredCount ?? CountValidSamples(savedMap, cancellation);
            var sampleCount = savedMap.SampleCount;
            lock (progressGate)
            {
                completed++;
                previews?.Publish(camera.ImageId, depth, reused);

                var action = reused ? "Reused" : "Found";
                context.Report("imageCheckpoint", new Dictionary<string, object?>
                {
                    ["stage"] = "depth",
                    ["imageId"] = camera.ImageId,
                    ["imageName"] = photo.Name,
                    ["validSamples"] = validSamples,
                    ["sampleCount"] = sampleCount,
                    ["reused"] = reused,
                    ["message"] = $"{photo.Name} · {action} {validSamples:N0}/{sampleCount:N0} valid depth samples ({100.0 * validSamples / sampleCount:F2}%) · {completed:N0}/{scene.Cameras.Count:N0} images ready",
                    ["completed"] = completed,
                    ["total"] = scene.Cameras.Count
                });
            }
        });

        lease?.Dispose();
        var originalUnits = depthUnits;
        if (project.Settings.RecoverCliffDepth)
        {
            context.BeginStep(Name, stepNames, stepIndex++, originalUnits.Length);
            depthUnits = cliffRecovery.Build(context, scene, originalUnits, semantics, subjectDistance);
        }

        context.BeginStep(Name, stepNames, stepIndex, 1);
        var artifact = context.Build("depth", depthUnits, directory =>
        {
            fileOperations.AtomicJson(Path.Combine(directory, "units.json"), depthUnits);
            fileOperations.AtomicJson(Path.Combine(directory, "subject-distance.json"), subjectDistance);
            if (project.Settings.RecoverCliffDepth)
            {
                fileOperations.AtomicJson(Path.Combine(directory, "original-units.json"), originalUnits);
            }
        }, () => new ProcessingMetadata { SourceArtifacts = depthUnits.ToList() });
        context.Publish("depth", artifact);
        context.ReportOperation(Name, new OperationProgress("Save depth result", "Depth result saved. All depth steps are complete.", 1, 1, "results"));
    }

    private DepthDecodedImageCache CreateImageCache(RunContext context, IReadOnlyList<Photo> aligned, long availableBytes)
    {
        if (context.Run.Target is not ("mesh" or "texture" or "export"))
        {
            return new DepthDecodedImageCache(availableBytes);
        }

        // Only retain small 64-pixel tile maps. Budget before enabling collection,
        // and keep the normal file-backed path for resumed or constrained runs.
        long required = 0;
        foreach (var photo in aligned)
        {
            if (photo.Width <= 0 || photo.Height <= 0)
            {
                return new DepthDecodedImageCache(availableBytes);
            }

            var cells = ((photo.Width + 63L) / 64) * ((photo.Height + 63L) / 64);
            var bytes = cells * sizeof(float) + 512;
            if (bytes > availableBytes / 8 - required)
            {
                return new DepthDecodedImageCache(availableBytes);
            }

            required += bytes;
        }

        var maps = new ConcurrentDictionary<string, PhotographSharpnessMap>(StringComparer.Ordinal);
        context.DepthSharpness = maps;
        return new DepthDecodedImageCache(availableBytes - required, (path, bitmap) =>
        {
            if (!maps.ContainsKey(path))
            {
                using var scope = context.Trace.Begin("Measure sharpness during depth decode", PerformanceSpanKind.Operation);
                maps.TryAdd(path, sharpness.Measure(bitmap, context.Cancellation));
            }
        });
    }

    private int CountValidSamples(DepthMap map, CancellationToken cancellation)
    {
        if (map.Samples == null)
        {
            return CountValid(map.Depth);
        }

        // Reused checkpoints need only depth statistics for their progress event.
        // Read contiguous depth records without materialising either full plane.
        var valid = 0;
        Span<float> buffer = stackalloc float[4096];
        for (var start = 0; start < map.SampleCount;)
        {
            cancellation.ThrowIfCancellationRequested();
            var batch = buffer[..Math.Min(buffer.Length, map.SampleCount - start)];
            map.ReadDepth(start, batch);
            valid += CountValid(batch);
            start += batch.Length;
        }

        return valid;
    }

    private int CountValid(ReadOnlySpan<float> values)
    {
        var count = 0;
        foreach (var value in values)
        {
            if (float.IsFinite(value) && value > 0)
            {
                count++;
            }
        }

        return count;
    }
}
