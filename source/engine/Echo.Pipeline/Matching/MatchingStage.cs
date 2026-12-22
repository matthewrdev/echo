using Echo.Compute;
using Echo.Geometry;
using Echo.Infrastructure;
using Echo.Matching;
using Echo.Models;
using Echo.Pipeline.Features;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Storage.Matching;
using Echo.Storage;

namespace Echo.Pipeline.Matching;

/// <summary>Selects image pairs and checkpoints descriptor matches after geometric verification.</summary>
public sealed class MatchingStage : IPipelineStage
{
    private readonly IFileOperations fileOperations;
    private readonly IFeatureMatcher featureMatcher;
    private readonly IImagePairSelector pairSelector;
    private readonly IImageWorkPlanner workPlanner;
    private readonly IOrderedWorkExecutor workExecutor;
    private readonly IFeatureSetCacheFactory cacheFactory;
    private readonly IComputeService? compute;
    private readonly IMatchingIndexStore indexes;
    private readonly ISceneSemanticArtifacts semanticArtifacts;

    public MatchingStage(IImagePairSelector pairSelector, IFileOperations fileOperations, IFeatureMatcher featureMatcher,
        IImageWorkPlanner workPlanner, IOrderedWorkExecutor workExecutor, IFeatureSetCacheFactory cacheFactory,
        IMatchingIndexStore indexes, ISceneSemanticArtifacts semanticArtifacts, IComputeService? compute = null)
    {
        this.fileOperations = fileOperations;
        this.featureMatcher = featureMatcher;
        this.pairSelector = pairSelector;
        this.workPlanner = workPlanner;
        this.workExecutor = workExecutor;
        this.cacheFactory = cacheFactory;
        this.compute = compute;
        this.indexes = indexes;
        this.semanticArtifacts = semanticArtifacts;
    }

    public string Name => "matching";
    public int Order => 1;

    public void Execute(RunContext context)
    {
        var project = context.Run.Snapshot;
        var images = context.Images;
        var cancellation = context.Cancellation;
        var featureUnits = context.ReadArtifact<Dictionary<string, string>>("features", "units.json");
        var wanted = pairSelector.Select(project, images, featureUnits);
        if (!project.Settings.MatchAllPairs && context.TerrainFootprints.Count > 0)
        {
            var candidates = wanted.Count;
            wanted = wanted.Where(pair => context.TerrainFootprints.All(area => area.Allows(pair))).ToArray();
            context.ReportProgress(Name, $"Excluded {candidates - wanted.Count:N0} pairs with insufficient shared terrain in the focal area.");
        }

        var linking = new PhotoLinkingTrace(project.Settings, images, wanted);
        var maskVegetation = project.Settings.ExcludeVegetationFromMatching;
        if (maskVegetation)
        {
            featureUnits = BuildFilteredFeatures(context, featureUnits);
            context.ReportProgress(Name, "Matching vegetation-filtered keypoints", 0, wanted.Count);
        }

        var photos = new Dictionary<string, Photo>(images.Count, StringComparer.Ordinal);
        foreach (var photo in images)
        {
            photos.Add(photo.Id, photo);
        }

        context.ReportProgress("matching", $"Selected {wanted.Count:N0} image pairs using {linking.Mode} linking.");

        var pairUnits = new List<string>();
        var preview = $"runs/{context.Run.Id}/previews/matching-v6";
        using var journal = context.Headless ? null : indexes.Open(context.Store.PathFor(preview + "/pairs.bin"));
        if (journal?.Count > wanted.Count)
        {
            throw new InvalidDataException("Matching journal contains pairs outside these run inputs.");
        }

        var publishInitialPreview = journal?.Count > 0 && context.LivePreviewsEnabled;
        if (publishInitialPreview && context.Run.Artifacts.GetValueOrDefault("matchingPreview") != preview)
        {
            context.Publish("matchingPreview", preview);
        }

        var plan = workPlanner.Matching(project.Settings, wanted.Count);
        using var lease = context.Allocation?.Schedule("Match pairs", wanted.Count, plan.EstimatedBytesPerWorker,
            plan.Workers, context.Cancellation, sharedBytes: plan.FeatureCacheBytes);
        var workers = lease?.Allocation.Workers ?? plan.Workers;
        using var cache = cacheFactory.Create(plan.FeatureCacheBytes);
        // Admit a pair's point and line searches together. Competing for a
        // device session twice per pair delays both verification and publication.
        var canSchedule = OperatingSystem.IsMacOS() && compute != null;
        var metal = canSchedule && project.Settings.ComputeBackend != ComputeBackend.Cpu;
        var capacity = metal ? Math.Max(1, compute!.MatchingConcurrency) : workers;
        using var descriptors = capacity < workers ? new SemaphoreSlim(capacity, capacity) : null;
        workExecutor.Run(wanted.Count, workers, index => BuildPair(context, wanted[index], photos, featureUnits, cache, descriptors), (index, unit) =>
        {
            var pair = wanted[index];
            pairUnits.Add(unit);
            var entry = indexes.Describe(context.Store.Root, unit, index, pair);
            journal?.Append(entry, publish: context.LivePreviewsEnabled);
            var publishPreview = journal != null && context.LivePreviewsEnabled;
            if (publishPreview && context.Run.Artifacts.GetValueOrDefault("matchingPreview") != preview)
            {
                context.Publish("matchingPreview", preview);
            }

            context.Report("pairCheckpoint", new Dictionary<string, object?>
            {
                ["stage"] = "matching",
                ["a"] = pair.A,
                ["b"] = pair.B,
                ["completed"] = pairUnits.Count,
                ["total"] = wanted.Count
            });
        }, cancellation);

        context.Trace.PhotoLinking(linking);

        object matchingInputs = maskVegetation ? new Dictionary<string, object?>
        {
            ["selectionVersion"] = 6,
            ["pairUnits"] = pairUnits,
            ["featureUnits"] = featureUnits
        } : new Dictionary<string, object?>
        {
            ["selectionVersion"] = 6,
            ["pairUnits"] = pairUnits
        };
        context.Publish("matching", context.Build("matching", matchingInputs, directory =>
        {
            fileOperations.AtomicJson(Path.Combine(directory, "units.json"), pairUnits);
            if (maskVegetation)
            {
                fileOperations.AtomicJson(Path.Combine(directory, "feature-units.json"), featureUnits);
            }

            var finalIndex = Path.Combine(directory, "pairs.bin");
            if (journal != null)
            {
                journal.CopyTo(finalIndex);
            }
            else
            {
                WriteFinalIndex(context.Store.Root, finalIndex, pairUnits);
            }

            fileOperations.AtomicJson(Path.Combine(directory, "selection.json"), new
            {
                selectionVersion = 6,
                project.Settings.FrustumPairNeighbours,
                project.Settings.PairSearchDistance,
                pairs = wanted.Select(pair => new { pair.A, pair.B }).ToArray()
            });
        }, algorithmVersion: "echo-matching-spatial6", sources: maskVegetation ? pairUnits.Concat(featureUnits.Values) : pairUnits));
    }

    private void WriteFinalIndex(string root, string path, IReadOnlyList<string> units)
    {
        using var journal = indexes.Open(path);
        for (var index = 0; index < units.Count; index++)
        {
            journal.Append(indexes.Describe(root, units[index], index), publish: false);
        }

        journal.CopyTo(path);
    }

    private Dictionary<string, string> BuildFilteredFeatures(RunContext context, IReadOnlyDictionary<string, string> originalUnits)
    {
        using var planes = new SemanticPlaneLease(semanticArtifacts.Build(context, context.Images, Name), context.Work, context.Cancellation, vegetation: true);
        var maps = planes.Maps;
        var masks = context.ReadArtifact<Dictionary<string, string>>("semantics", "units.json");
        var units = new Dictionary<string, string>(context.Images.Count, StringComparer.Ordinal);
        foreach (var photo in context.Images)
        {
            var original = originalUnits[photo.Id];
            var filtered = context.Build("matching-feature-image", new Dictionary<string, object?>
            {
                ["original"] = original,
                ["width"] = photo.Width,
                ["height"] = photo.Height,
                ["mask"] = masks[photo.Id]
            }, directory =>
            {
                var source = context.ReadData<FeatureSet>(context.Store.PathFor(original + "/features.json"));
                var result = VegetationFeatureFilter.Filter(photo, source, maps[photo.Id]);
                fileOperations.AtomicJson(Path.Combine(directory, "features.json"), result);
                context.ReportProgress(Name,
                    $"{photo.Name} · Excluded {source.Features.Count - result.Features.Count:N0} vegetation keypoints");
            }, algorithmVersion: "echo-matching-vegetation1", sources: [original, masks[photo.Id]]);
            units.Add(photo.Id, filtered);
        }

        return units;
    }

    private string BuildPair(RunContext context, PhotoLink pair, IReadOnlyDictionary<string, Photo> photos, IReadOnlyDictionary<string, string> featureUnits, FeatureSetCache cache, SemaphoreSlim? descriptors)
    {
        var project = context.Run.Snapshot;
        var cancellation = context.Cancellation;
        var hints = project.Hints.Where(hint => AppliesToPair(hint, pair)).ToArray();
        return context.Build("match-pair", new Dictionary<string, object?>
        {
            ["a"] = featureUnits[pair.A],
            ["b"] = featureUnits[pair.B],
            ["hints"] = hints,
            ["matcherVersion"] = 6,
            ["computeBackend"] = project.Settings.ComputeBackend,
            ["computeImplementation"] = context.ComputeImplementation(ComputeOperation.Matching),
            ["matchRatioThreshold"] = project.Settings.MatchRatioThreshold,
            ["matchDistanceThreshold"] = project.Settings.MatchDistanceThreshold
        }, directory =>
        {
            context.Trace.Operation(new OperationProgress("Load feature descriptors", "Reading pair inputs"));
            var a = cache.Read(context.Store.PathFor(featureUnits[pair.A] + "/features.json"), cancellation);
            var b = cache.Read(context.Store.PathFor(featureUnits[pair.B] + "/features.json"), cancellation);
            context.Trace.Operation(new OperationProgress("Descriptor matching", "Matching image pair"));
            ImagePair matches;
            SemaphoreSlim? admission = null;
            try
            {
                if (descriptors != null)
                {
                    using var wait = context.Trace.Begin("Wait for Metal pair admission", PerformanceSpanKind.Wait, PerformanceBackend.Metal, "matching");
                    descriptors.Wait(cancellation);
                    admission = descriptors;
                }

                matches = featureMatcher.Match(a, b, project.Settings, cancellation);
            }
            finally
            {
                admission?.Release();
            }

            foreach (var hint in hints)
            {
                matches.Matches.Add(new Match
                {
                    A = hint.ImageId == pair.A ? hint.Pixel! : hint.OtherPixel!,
                    B = hint.ImageId == pair.A ? hint.OtherPixel! : hint.Pixel!,
                    Manual = true
                });
            }

            context.Trace.Operation(new OperationProgress("Verify image geometry", "Rejecting inconsistent matches"));
            ImagePairVerifier.Verify(photos[pair.A], photos[pair.B], matches, cancellation, compute, project.Settings.ComputeBackend,
                project.Settings.GuidedAlignmentPass ? context.GuidedSeeds : null);
            context.Trace.Operation(new OperationProgress("Save matched pair", "Saving verified correspondences", matches.Matches.Count, matches.Matches.Count, "matches"));
            fileOperations.AtomicJson(Path.Combine(directory, "pair.json"), matches);
        }, sources: [featureUnits[pair.A], featureUnits[pair.B]]);
    }

    private bool AppliesToPair(Hint hint, PhotoLink pair)
    {
        var sameOrder = hint.ImageId == pair.A && hint.OtherImageId == pair.B;
        var reversedOrder = hint.ImageId == pair.B && hint.OtherImageId == pair.A;
        var applies = hint.Enabled && hint.Type == "tie" && (sameOrder || reversedOrder);
        return applies;
    }
}
