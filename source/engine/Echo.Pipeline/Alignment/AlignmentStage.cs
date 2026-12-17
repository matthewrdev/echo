using Echo.Pipeline.Artifacts;
using System.Diagnostics;
using Echo.Compute;
using Echo.Infrastructure;
using Echo.Matching;
using Echo.Models;
using Echo.Optimization;
using Echo.Pipeline.Exporting;
using Echo.Pipeline.Features;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Reconstruction;
using Echo.Storage.Matching;

namespace Echo.Pipeline.Alignment;

/// <summary>Coordinates initial camera alignment, guided recovery, survey control and sparse-scene publication.</summary>
public sealed class AlignmentStage : IPipelineStage
{
    private readonly IFileOperations fileOperations;
    private readonly IJsonCodec jsonCodec;
    private readonly IReconstructor reconstructor;
    private readonly IPlyWriter plyWriter;
    private readonly IGuidedFeatureMatcher guidedMatcher;
    private readonly IBundleAdjuster bundleAdjuster;
    private readonly IImageWorkPlanner workPlanner;
    private readonly IOrderedWorkExecutor workExecutor;
    private readonly IFeatureSetCacheFactory cacheFactory;
    private readonly IAlignmentPreviewWriter previewWriter;
    private readonly IMatchArtifactStore matchArtifacts;
    private readonly ISurveyControl surveyControl;
    private readonly IComputeService compute;
    private readonly ILensRectifier rectifier;
    private readonly ISceneSemanticArtifacts semanticArtifacts;

    public AlignmentStage(IFileOperations fileOperations, IJsonCodec jsonCodec, IReconstructor reconstructor, IPlyWriter plyWriter,
        IGuidedFeatureMatcher guidedMatcher, IBundleAdjuster bundleAdjuster, IImageWorkPlanner workPlanner,
        IOrderedWorkExecutor workExecutor, IFeatureSetCacheFactory cacheFactory, IAlignmentPreviewWriter previewWriter, IMatchArtifactStore matchArtifacts,
        ISurveyControl surveyControl, IComputeService compute, ILensRectifier rectifier, ISceneSemanticArtifacts semanticArtifacts)
    {
        this.fileOperations = fileOperations;
        this.jsonCodec = jsonCodec;
        this.reconstructor = reconstructor;
        this.plyWriter = plyWriter;
        this.guidedMatcher = guidedMatcher;
        this.bundleAdjuster = bundleAdjuster;
        this.workPlanner = workPlanner;
        this.workExecutor = workExecutor;
        this.cacheFactory = cacheFactory;
        this.previewWriter = previewWriter;
        this.matchArtifacts = matchArtifacts;
        this.surveyControl = surveyControl;
        this.compute = compute;
        this.rectifier = rectifier;
        this.semanticArtifacts = semanticArtifacts;
    }

    public string Name => "alignment";
    public int Order => 2;

    public void Execute(RunContext context)
    {
        var progress = new AlignmentProgress(context.Run.Snapshot.Settings.GuidedAlignmentPass,
            update => context.ReportOperation(Name, update));
        progress.Report(new OperationProgress("Load match index", "Loading verified image correspondence index…"));
        var previewPublisher = context.Headless ? null : new RunPreviewPublisher(context, fileOperations, RunPreviewStage.Alignment);
        bool WantsPreview() => previewPublisher?.IsDue == true;
        void Preview(ReconstructionScene scene)
        {
            if (previewPublisher?.IsDue == true && scene.Points.Count > 0)
            {
                previewPublisher.PublishAlignment(AlignmentPreviewSampler.Sample(scene), previewWriter);
            }
        }
        var project = context.Run.Snapshot;
        var pairUnits = context.ReadArtifact<List<string>>("matching", "units.json");
        List<ImagePair>? loadedPairs = null;
        ImagePair LoadPair(int index)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            return loadedPairs?[index] ?? matchArtifacts.Read(context.Store.PathFor(pairUnits[index] + "/pair.json"));
        }

        List<ImagePair> LoadPairs() => loadedPairs ??= Enumerable.Range(0, pairUnits.Count).Select(LoadPair).ToList();

        context.Trace.EndOperation();
        var initial = context.Build("alignment-initial", new Dictionary<string, object?>
        {
            ["algorithmVersion"] = 15,
            ["bundleSolver"] = bundleAdjuster.SolverImplementation,
            ["computeBackend"] = project.Settings.ComputeBackend,
            ["computeImplementation"] = context.ComputeImplementation(ComputeOperation.Alignment),
            ["pairUnits"] = pairUnits,
            ["cameras"] = context.Images,
            ["bundleIterations"] = project.Settings.BundleIterations,
            ["hints"] = project.Hints
        }, directory =>
        {
            semanticArtifacts.PrepareForDepth(context);
            progress.Begin(AlignmentPhase.LoadMatches, "Loading verified image correspondences…");
            var pairs = LoadPairs();
            progress.Begin(AlignmentPhase.InitialSolve, "Initial alignment: verifying image geometry and refining camera poses.");
            var scene = reconstructor.Align(project, pairs, context.Cancellation, context.Headless ? null : Preview, progress.Report, WantsPreview);
            progress.Begin(AlignmentPhase.SaveInitial, "Saving initial cameras and sparse points…");
            fileOperations.AtomicData(Path.Combine(directory, "scene.json"), scene);
            WriteSparsePoints(directory, scene);
        }, algorithmVersion: "echo-alignment-initial15-component-seed1", sources: pairUnits);

        GuidedPairCache? results = null;
        var recoveryUnits = project.Settings.GuidedAlignmentPass
            ? RecoverPairs(context, pairUnits, loadedPairs, LoadPair, progress, out results) : [];
        // The next checkpoint has its own progress scope. Close the parent operation
        // here so reconciliation, calibration and the final solve do not count as matching.
        context.Trace.EndOperation();
        var hasSurveyPoints = project.Hints.Any(hint => hint.Enabled && hint.Type is "ground-control" or "survey-check");
        var alignment = context.Build(Name, new Dictionary<string, object?>
        {
            ["algorithmVersion"] = hasSurveyPoints ? 16 : 15,
            ["bundleSolver"] = bundleAdjuster.SolverImplementation,
            ["computeBackend"] = project.Settings.ComputeBackend,
            ["computeImplementation"] = context.ComputeImplementation(ComputeOperation.Alignment),
            ["initial"] = initial,
            ["recoveryUnits"] = recoveryUnits,
            ["guidedAlignmentPass"] = project.Settings.GuidedAlignmentPass,
            ["bundleIterations"] = project.Settings.BundleIterations
        }, directory =>
        {
            var initialScene = jsonCodec.Read<ReconstructionScene>(context.Store.PathFor(initial + "/scene.json"));
            ReconstructionScene? repaired = null;
            if (initialScene.Origin != null && initialScene.Bundle != null)
            {
                var finalPhase = project.Settings.GuidedAlignmentPass ? AlignmentPhase.ValidateRecovery : AlignmentPhase.SaveAlignment;
                progress.Begin(finalPhase, "Checking camera poses against verified photo overlaps…");
                repaired = reconstructor.TryReconcileOverlaps(project, initialScene, LoadPairs(), context.Cancellation, progress.Report);
                if (repaired != null)
                {
                    context.ReportProgress(Name, "Reconciled inconsistent camera overlaps and rebuilt sparse points.");
                    Preview(repaired);
                }
            }

            if (project.Settings.GuidedAlignmentPass)
            {
                progress.Begin(AlignmentPhase.ValidateRecovery, "Checking recovered image correspondences…");
            }

            var pairs = recoveryUnits.Count == 0 ? [] : LoadPairs();
            var originalPairs = new List<ImagePair>(pairs);
            var recoveredPairs = ApplyRecoveredPairs(context, pairs, recoveryUnits, results);
            AlignmentRecoveryAssessment? assessment = null;
            IReadOnlyList<ImagePair>? acceptedRecovery = null;
            var trackCache = new BundleTrackCache();
            var scene = repaired;
            if (recoveredPairs > 0)
            {
                var established = repaired ?? initialScene;
                context.ReportProgress(Name, $"Second alignment: jointly refining cameras and points with {recoveredPairs:N0} strengthened image pairs.");
                var validated = AlignmentRecoveryFilter.Filter(project, established, originalPairs, pairs, context.Cancellation,
                    (completed, total) => progress.Report(new OperationProgress("Validate recovery",
                        $"Checking image pair {completed:N0} of {total:N0} against existing 3D landmarks.", completed, total, "image pairs")), compute);
                // Keep speculative recovery local until its support has been assessed.
                scene = CopyForBundle(established);
                try
                {
                    progress.Begin(AlignmentPhase.RefineRecovery, "Refining cameras and points with validated recovered matches…");
                    bundleAdjuster.Refine(project, scene, validated, context.Cancellation, context.Headless ? null : Preview, progress.Report, previewRequested: WantsPreview, cache: trackCache);
                    progress.Begin(AlignmentPhase.AssessRecovery, "Comparing the recovered solution with the initial alignment…");
                    assessment = AlignmentRecoveryEvaluator.Evaluate(established, scene);
                    if (assessment.Accepted)
                    {
                        acceptedRecovery = validated;
                    }
                }
                catch (EchoException error) when (error.ExitCode == 5)
                {
                    progress.Begin(AlignmentPhase.AssessRecovery, "Checking recovery stability…");
                    assessment = new AlignmentRecoveryAssessment
                    {
                        Reason = $"Second pass could not produce a stable solution: {error.Message} Kept the initial verified alignment."
                    };
                }

                if (!assessment.Accepted)
                {
                    scene = established;
                    scene.Warnings.Add(assessment.Reason);
                }

                context.ReportProgress(Name, assessment.Reason);
                Preview(scene);
            }

            if (hasSurveyPoints)
            {
                scene ??= initialScene;
                var survey = surveyControl.Apply(project, scene, context.Cancellation);
                var controls = survey.Points.Where(point => point.UsedAsControl).Select(point => point.Id).ToHashSet(StringComparer.Ordinal);
                if (controls.Count >= 3)
                {
                    context.ReportProgress(Name, "Refining the final alignment against surveyed ground control.");
                    bundleAdjuster.Refine(project, scene, acceptedRecovery ?? LoadPairs(), context.Cancellation, progress: progress.Report,
                        groundControlIds: controls);
                    survey = surveyControl.Measure(project, scene, controls, context.Cancellation);
                }

                fileOperations.AtomicJson(Path.Combine(directory, "survey-control.json"), survey);
            }

            var baseline = scene ?? initialScene;
            if (!hasSurveyPoints && RadialCalibrationPolicy.CanFit(project, baseline))
            {
                var calibrated = Calibrate(context, directory, baseline, acceptedRecovery ?? LoadPairs(), progress, trackCache);
                scene = calibrated ?? scene;
            }

            var finalScene = scene ?? initialScene;
            var removed = SparsePointFilter.Apply(finalScene, context.Cancellation);
            if (removed > 0)
            {
                scene = finalScene;
                context.ReportProgress(Name, $"Removed {removed:N0} sparse observations with poor parallax or isolated positions.");
            }

            progress.Begin(AlignmentPhase.SaveAlignment, "Saving the verified alignment…");
            fileOperations.AtomicJson(Path.Combine(directory, "recovery.json"), new
            {
                initial,
                recoveryUnits,
                recoveredPairs,
                assessment
            });
            if (scene == null)
            {
                ShareInitialScene(context, initial, directory);
            }
            else
            {
                fileOperations.AtomicData(Path.Combine(directory, "scene.json"), scene);
                WriteSparsePoints(directory, scene);
            }

            progress.Report(new OperationProgress("Save alignment", "Cameras and sparse points saved.", 3, 3, "files"));
        }, algorithmVersion: "echo-0.1.0-bundle9-radial1-accelerate1-sparse2", sources: [initial, .. recoveryUnits]);
        context.Publish(Name, alignment);
        context.UseRectifiedImages(alignment);
    }

    private ReconstructionScene? Calibrate(RunContext context, string directory, ReconstructionScene baseline,
        IReadOnlyList<ImagePair> pairs, AlignmentProgress progress, BundleTrackCache trackCache)
    {
        var project = context.Run.Snapshot;
        var candidate = CopyForBundle(baseline);
        context.ReportProgress(Name, "Refining shared focal length and radial lens distortion.");
        RadialLens lens;
        try
        {
            lens = bundleAdjuster.RefineRadial(project, candidate, pairs, context.Cancellation, progress.Report, trackCache);
        }
        catch (EchoException error) when (error.ExitCode == 5)
        {
            context.ReportProgress(Name, $"Retaining the verified alignment after radial refinement failed. {error.Message}");
            return null;
        }

        var photo = context.Images.First(image => image.Id == candidate.Cameras[0].ImageId);
        var calibration = RadialCalibrationPolicy.Assess(photo, baseline, candidate, lens);
        if (calibration == null)
        {
            context.ReportProgress(Name, "Retaining the verified alignment after checking radial fit and track support.");
            return null;
        }

        context.ReportProgress(Name, $"Rectifying photographs with k1={lens.K1:G6}, k2={lens.K2:G6}.");
        rectifier.Rectify(context, directory, candidate, calibration);
        candidate.Warnings.RemoveAll(text => text.Contains("no lens-distortion calibration", StringComparison.OrdinalIgnoreCase));
        candidate.Warnings.Add("Camera poses and image measurements refer to the rectified photographs in the alignment artifact.");
        return candidate;
    }

    private ReconstructionScene CopyForBundle(ReconstructionScene scene) => new()
    {
        Origin = scene.Origin,
        Frame = scene.Frame,
        Unplaced = [.. scene.Unplaced],
        Warnings = [.. scene.Warnings],
        Cameras = scene.Cameras.Select(camera => new CameraPose
        {
            ImageId = camera.ImageId,
            Centre = [.. camera.Centre],
            Rotation = [.. camera.Rotation],
            Source = camera.Source,
            FocalPixels = camera.FocalPixels
        }).ToList()
    };

    private void ShareInitialScene(RunContext context, string initial, string directory)
    {
        var source = context.Store.PathFor(initial);
        var manifest = jsonCodec.Read<Artifact>(Path.Combine(source, "manifest.json"));
        foreach (var entry in manifest.Files)
        {
            var name = entry.Key;
            var isPayload = name.StartsWith("scene-", StringComparison.Ordinal) && name.EndsWith(".bin", StringComparison.Ordinal)
                && name == Path.GetFileName(name);
            if (name is "scene.json" or "points.ply" || isPayload)
            {
                context.Cancellation.ThrowIfCancellationRequested();
                fileOperations.CopyVerified(Path.Combine(source, name), Path.Combine(directory, name), entry.Value);
            }
        }

        if (!manifest.Files.ContainsKey("points.ply"))
        {
            var scene = context.ReadData<ReconstructionScene>(Path.Combine(source, "scene.json"));
            WriteSparsePoints(directory, scene);
        }
    }

    private void WriteSparsePoints(string directory, ReconstructionScene scene)
    {
        var positions = new double[scene.Points.Count][];
        for (var index = 0; index < positions.Length; index++)
        {
            positions[index] = scene.Points[index].Position;
        }

        plyWriter.Write(Path.Combine(directory, "points.ply"), positions);
    }

    private List<string> RecoverPairs(RunContext context, List<string> pairUnits, List<ImagePair>? pairs,
        Func<int, ImagePair> loadPair, AlignmentProgress progress, out GuidedPairCache? results)
    {
        progress.Begin(AlignmentPhase.GuidedMatching, "Searching for additional verified image matches…");
        var settings = context.Run.Snapshot.Settings;
        var features = settings.ExcludeVegetationFromMatching
            ? context.ReadArtifact<Dictionary<string, string>>("matching", "feature-units.json")
            : context.ReadArtifact<Dictionary<string, string>>("features", "units.json");
        var photos = new Dictionary<string, Photo>(context.Images.Count, StringComparer.Ordinal);
        foreach (var photo in context.Images)
        {
            photos.Add(photo.Id, photo);
        }

        var units = new List<string>(pairUnits.Count);
        var plan = workPlanner.Matching(settings, pairUnits.Count);
        var resources = context.Allocation;
        var headroom = (resources?.AvailableBytes ?? 0) - plan.FeatureCacheBytes - plan.Workers * plan.EstimatedBytesPerWorker;
        var budget = resources?.UnderPressure == false ? Math.Min(plan.FeatureCacheBytes, headroom / 4) : 0;
        var retained = budget > 0 ? new GuidedPairCache(pairUnits.Count, budget) : null;
        results = retained;
        var guidedCache = new GuidedFeatureCache();
        using var cache = cacheFactory.Create(plan.FeatureCacheBytes);
        // Limit private files to four handles per pair. Reuse checks and computation finish
        // before the flush phase so metadata writes cannot contend with durable syncs.
        var batchSize = Math.Min(32, plan.Workers * 2);
        for (var first = 0; first < pairUnits.Count; first += batchSize)
        {
            var count = Math.Min(batchSize, pairUnits.Count - first);
            using var batch = new GuidedCheckpointBatch(count);
            var start = Stopwatch.GetTimestamp();
            workExecutor.Run(count, plan.Workers, offset =>
            {
                var index = first + offset;
                return BuildRecoveryPair(context, pairUnits[index], pairs?[index], () => loadPair(index), photos, features,
                    cache, guidedCache, retained, index, batch[offset]);
            }, (_, unit) => units.Add(unit), context.Cancellation);
            context.Trace.Measurement("Guided preparation", Stopwatch.GetElapsedTime(start).TotalMilliseconds, "ms");
            batch.Publish(context, plan.Workers);
            progress.Report(new OperationProgress("Guided matching",
                $"Searching and validating overlap in image pair {units.Count:N0} of {pairUnits.Count:N0}.", units.Count, pairUnits.Count, "image pairs"));
        }

        return units;
    }

    private string BuildRecoveryPair(RunContext context, string initialPair, ImagePair? saved, Func<ImagePair> loadPair,
        IReadOnlyDictionary<string, Photo> photos, IReadOnlyDictionary<string, string> features, FeatureSetCache cache, GuidedFeatureCache guidedCache,
        GuidedPairCache? retained, int index, PendingCheckpoint pending)
    {
        var settings = context.Run.Snapshot.Settings;
        var header = saved == null ? matchArtifacts.Header(context.Store.PathFor(initialPair + "/pair.json")) : null;
        var leftId = saved?.A ?? header!.A;
        var rightId = saved?.B ?? header!.B;
        var threshold = Math.Max(photos[leftId].Width, photos[rightId].Width) / 1000.0;
        return context.Build("alignment-guided-pair", new Dictionary<string, object?>
        {
            ["algorithmVersion"] = 2,
            ["computeBackend"] = settings.ComputeBackend,
            ["computeImplementation"] = context.ComputeImplementation(ComputeOperation.Alignment),
            ["initialPair"] = initialPair,
            ["left"] = features[leftId],
            ["right"] = features[rightId],
            ["threshold"] = threshold,
            ["matchRatioThreshold"] = settings.MatchRatioThreshold,
            ["matchDistanceThreshold"] = settings.MatchDistanceThreshold
        }, directory =>
        {
            var start = Stopwatch.GetTimestamp();
            context.Cancellation.ThrowIfCancellationRequested();
            var pair = saved ?? loadPair();
            var reused = context.GuidedSeeds.TryGet(pair, threshold, compute, settings.ComputeBackend, out var seed);
            if (reused && seed == null)
            {
                context.Trace.Measurement("Guided weak seeds skipped", 1, "pairs");
                WriteGuidedPair(context, pending, new ImagePair { A = pair.A, B = pair.B }, retained, index);
                return;
            }

            if (reused)
            {
                context.Trace.Measurement("Guided matrices reused", 1, "pairs");
            }

            var left = cache.Read(context.Store.PathFor(features[leftId] + "/features.json"), context.Cancellation);
            var right = cache.Read(context.Store.PathFor(features[rightId] + "/features.json"), context.Cancellation);
            context.Trace.Measurement("Guided input loading", Stopwatch.GetElapsedTime(start).TotalMilliseconds, "ms");
            var recovered = guidedMatcher.Recover(left, right, pair.Matches, settings, threshold, context.Cancellation, guidedCache,
                (name, elapsed) => context.Trace.Measurement(name, elapsed, "ms"), seed);
            WriteGuidedPair(context, pending, recovered ?? new ImagePair { A = pair.A, B = pair.B }, retained, index);
        }, sources: [initialPair, features[leftId], features[rightId]], pending: pending);
    }

    private void WriteGuidedPair(RunContext context, PendingCheckpoint pending, ImagePair pair, GuidedPairCache? retained, int index)
    {
        var start = Stopwatch.GetTimestamp();
        matchArtifacts.WriteStaged(pending.Files!, pair, context.Cancellation);
        retained?.Retain(index, pair);
        context.Trace.Measurement("Guided pair write", Stopwatch.GetElapsedTime(start).TotalMilliseconds, "ms");
    }

    private int ApplyRecoveredPairs(RunContext context, List<ImagePair> pairs, List<string> units, GuidedPairCache? results)
    {
        var start = Stopwatch.GetTimestamp();
        var reused = 0;
        var count = 0;
        for (var index = 0; index < units.Count; index++)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            var recovered = results?.Take(index);
            if (recovered == null)
            {
                recovered = matchArtifacts.Read(context.Store.PathFor(units[index] + "/pair.json"));
            }
            else
            {
                reused++;
            }

            if (recovered.Matches.Count == 0)
            {
                continue;
            }

            foreach (var match in pairs[index].Matches)
            {
                if (match.Manual)
                {
                    recovered.Matches.Add(match);
                }
            }

            recovered.LineMatches = pairs[index].LineMatches;
            pairs[index] = recovered;
            count++;
        }

        context.Trace.Measurement("Guided pairs retained", reused, "pairs");
        context.Trace.Measurement("Guided pairs reloaded", units.Count - reused, "pairs");
        context.Trace.Measurement("Guided apply pairs", Stopwatch.GetElapsedTime(start).TotalMilliseconds, "ms");
        return count;
    }

}
