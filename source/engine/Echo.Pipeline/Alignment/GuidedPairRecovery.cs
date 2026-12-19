using System.Diagnostics;
using Echo.Compute;
using Echo.Matching;
using Echo.Models;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.Features;
using Echo.Pipeline.Runs;
using Echo.Storage.Matching;

namespace Echo.Pipeline.Alignment;

internal sealed class GuidedPairRecovery : IGuidedPairRecovery
{
    private readonly IGuidedFeatureMatcher guidedMatcher;
    private readonly IImageWorkPlanner workPlanner;
    private readonly IOrderedWorkExecutor workExecutor;
    private readonly IFeatureSetCacheFactory cacheFactory;
    private readonly IMatchArtifactStore matchArtifacts;
    private readonly IComputeService compute;

    public GuidedPairRecovery(IGuidedFeatureMatcher guidedMatcher,
        IImageWorkPlanner workPlanner,
        IOrderedWorkExecutor workExecutor,
        IFeatureSetCacheFactory cacheFactory,
        IMatchArtifactStore matchArtifacts,
        IComputeService compute)
    {
        this.guidedMatcher = guidedMatcher;
        this.workPlanner = workPlanner;
        this.workExecutor = workExecutor;
        this.cacheFactory = cacheFactory;
        this.matchArtifacts = matchArtifacts;
        this.compute = compute;
    }

    public List<string> RecoverPairs(RunContext context, List<string> pairUnits, List<ImagePair>? pairs,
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

    public int ApplyRecoveredPairs(RunContext context, List<ImagePair> pairs, List<string> units, GuidedPairCache? results)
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
