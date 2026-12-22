using Echo.Depth;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.SceneSemantics;

namespace Echo.Pipeline.Semantics;

public sealed class SceneSemanticArtifacts : ISceneSemanticArtifacts
{
    private readonly ISemanticMapCache cache;
    private readonly ISemanticModelProvider modelProvider;
    private readonly ISceneSegmenter segmenter;
    private readonly IFileOperations files;
    private readonly IOrderedWorkExecutor workExecutor;

    public SceneSemanticArtifacts(ISemanticModelProvider modelProvider, ISceneSegmenter segmenter, IFileOperations files,
        IOrderedWorkExecutor workExecutor, ISemanticMapCache cache)
    {
        this.modelProvider = modelProvider;
        this.segmenter = segmenter;
        this.files = files;
        this.workExecutor = workExecutor;
        this.cache = cache;
    }

    public void PrepareForDepth(RunContext context)
    {
        // A cold Core ML session can take longer to compile than the initial solve.
        // Only prepare the model. Classification must use the final rectified pixels.
        var settings = context.Run.Snapshot.Settings;
        var depthTarget = context.Run.Target is "depth" or "cloud" or "fusion" or "mesh" or "texture" or "export";
        var enabled = settings.SemanticMode != SemanticMode.Off && !settings.ExcludeVegetationFromMatching;
        var requested = depthTarget && enabled && SemanticRequirements.ForDepth(settings, context.Run.Target);
        if (!requested)
        {
            return;
        }

        var resources = context.Allocation;
        var hasCapacity = resources is { AvailableWorkers: >= 8, AvailableBytes: >= 8L << 30, UnderPressure: false };
        var supportsCoreML = OperatingSystem.IsMacOS() && settings.ComputeBackend != ComputeBackend.Cpu;
        if (!hasCapacity || !supportsCoreML)
        {
            return;
        }

        if (cache.MayHaveEntries || Directory.Exists(context.Store.PathFor("artifacts/semantic-image")))
        {
            return;
        }

        var backend = settings.ComputeBackend;
        var kind = new SemanticInferencePlan(settings).Model;
        var cancellation = context.Cancellation;
        var lease = resources!.TryAcquire(new Echo.Resources.ResourceRequest("Prepare classifier", 1, 2L << 30, 1), cancellation);
        if (lease == null)
        {
            return;
        }

        context.SemanticPreparation.Start(() =>
        {
            using (lease)
            {
                try
                {
                    var model = modelProvider.FindVerified(cancellation, kind);
                    if (model == null || segmenter.GetImplementation(backend) != SceneSegmenter.CoreMLImplementation)
                    {
                        return null;
                    }

                    cancellation.ThrowIfCancellationRequested();
                    return segmenter.Open(model, backend, kind);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    // Setup is speculative. A real miss still uses the normal, diagnostic load path.
                    return null;
                }
            }
        });
    }

    public IReadOnlyDictionary<string, SemanticMap> Build(RunContext context, IReadOnlyList<Photo> images,
        string progressStage = "depth", Action<SemanticMap>? onClassified = null, ReconstructionScene? scene = null)
    {
        var maps = new Dictionary<string, SemanticMap>();
        var units = new Dictionary<string, string>();
        var classified = 0;
        var shared = 0;
        var backend = context.Run.Snapshot.Settings.ComputeBackend;
        var plan = new SemanticInferencePlan(context.Run.Snapshot.Settings);
        if (plan.Mode == SemanticMode.Off)
        {
            return maps;
        }

        var skyOnly = plan.Model == SemanticModelKind.Sky;
        var fingerprint = modelProvider.FingerprintFor(plan.Model);
        // In production depth supplies the rectified scene. No camera or horizon
        // is available for standalone photo classification.
        var needsScene = plan.UsesAlignment && scene == null;
        if (needsScene && context.Run.Artifacts.ContainsKey("alignment"))
        {
            scene = context.Scene();
        }

        var observations = plan.UsesAlignment && scene != null
            ? new Lazy<SkyObservationIndex>(() => new SkyObservationIndex(scene, context.Cancellation))
            : null;
        var cameras = skyOnly && scene?.Origin != null
            ? scene.Cameras.ToDictionary(camera => camera.ImageId, StringComparer.Ordinal) : null;
        var labels = skyOnly ? "sky" : "sky, vegetation and rock";
        var resolutionDivisor = plan.ResolutionDivisor;
        var implementation = segmenter.GetImplementation(backend);
        ReportPurpose(context, progressStage, labels);
        ISceneSegmentationSession? session = null;
        var sessionGate = new object();
        const long photoBytes = 512L * 1024 * 1024;
        // Include decode, resizing and persistence in the photo window.
        // The model session separately limits simultaneous native runs.
        var window = plan.Mode == SemanticMode.SinglePass ? 2 : 4;
        using var admission = context.Allocation?.Schedule("Semantic classification", images.Count, photoBytes,
            window, context.Cancellation, threadsPerWorker: 3);
        var workers = admission?.Allocation.Workers ?? Echo.Resources.ResourceSizing.Workers(images.Count,
            window, 3, bytesPerWorker: photoBytes, availableBytes: context.WorkingMemoryBytes);
        try
        {
            workExecutor.Run(images.Count, workers, index =>
            {
                var photo = images[index];
                context.Cancellation.ThrowIfCancellationRequested();
                var source = SemanticMapSource.Project;
                SemanticMap? detected = null;
                var camera = cameras?.GetValueOrDefault(photo.Id);
                var inputs = new Dictionary<string, object?>
                {
                    ["id"] = photo.Id,
                    ["hash"] = photo.Hash,
                    ["sourceHash"] = photo.SourceHash,
                    ["fingerprint"] = fingerprint,
                    ["implementation"] = implementation
                };
                if (resolutionDivisor != 0)
                {
                    inputs["resolutionDivisor"] = resolutionDivisor;
                }

                if (observations != null)
                {
                    inputs["alignment"] = context.Artifact("alignment");
                }

                // A previous full map is sufficient for a sky-only request, never the reverse.
                IReadOnlyList<object>? compatible = null;
                if (plan.FullSkyOnly)
                {
                    compatible = [new Dictionary<string, object?>(inputs)];
                    inputs["skyOnly"] = plan.CacheVersion;
                }

                var unit = context.Build("semantic-image", inputs, directory =>
                {
                    var key = SemanticCacheKeys.Create(photo.SourceHash, fingerprint, implementation,
                        plan.PhotoCacheVersion(camera), resolutionDivisor);
                    detected = key == null ? null : cache.Read(key, photo.Id, context.Cancellation);
                    var tryMaterialMap = key != null && plan.FullSkyOnly;
                    if (detected == null && tryMaterialMap)
                    {
                        var fullKey = SemanticCacheKeys.Create(photo.SourceHash, fingerprint, implementation, plan.AlgorithmVersion, resolutionDivisor);
                        detected = fullKey == null ? null : cache.Read(fullKey, photo.Id, context.Cancellation);
                    }

                    source = detected == null ? SemanticMapSource.Inference : SemanticMapSource.SharedCache;
                    if (detected == null)
                    {
                        detected = Detect(photo, camera);
                        if (key != null)
                        {
                            cache.Store(key, detected, context.Cancellation);
                        }
                    }

                    if (observations != null)
                    {
                        detected = observations.Value.Protect(photo, detected, context.Cancellation, out var protectedCells);
                        context.Trace.Measurement("Sky cells protected by triangulation", protectedCells, "cells");
                    }

                    files.AtomicData(Path.Combine(directory, "semantics.json"), detected, context.Cancellation);
                }, algorithmVersion: plan.AlgorithmVersion, compatibleInputs: compatible);
                return new SemanticArtifactCheckpoint
                {
                    Unit = unit,
                    Map = detected ?? context.ReadData<SemanticMap>(context.Store.PathFor(unit + "/semantics.json")),
                    Source = source
                };
            }, (index, checkpoint) =>
            {
                var photo = images[index];
                units.Add(photo.Id, checkpoint.Unit);
                maps.Add(photo.Id, checkpoint.Map);
                if (checkpoint.Source == SemanticMapSource.Inference)
                {
                    classified++;
                    onClassified?.Invoke(checkpoint.Map);
                }

                shared += checkpoint.Source == SemanticMapSource.SharedCache ? 1 : 0;
                var action = checkpoint.Source switch
                {
                    SemanticMapSource.Inference => $"Saved new {labels} classification",
                    SemanticMapSource.SharedCache => $"Reused shared {labels} classification",
                    _ => $"Reused saved {labels} classification"
                };
                context.ReportProgress(progressStage, $"{action} · {photo.Name} · {maps.Count}/{images.Count}",
                    maps.Count, images.Count, unit: "images");
            }, context.Cancellation);
        }
        finally
        {
            session?.Dispose();
            context.SemanticPreparation.Dispose();
        }

        var artifact = context.Build("semantics", units, directory => files.AtomicJson(Path.Combine(directory, "units.json"), units),
            () => new ProcessingMetadata { SourceArtifacts = units.Values.ToList() });
        context.Publish("semantics", artifact);
        context.ReportProgress(progressStage, $"Photo classification ready: {classified} processed locally, {shared} reused from the local cache, {maps.Count - classified - shared} reused from this project's saved results.");
        return maps;

        SemanticMap Detect(Photo photo, CameraPose? camera)
        {
            lock (sessionGate)
            {
                session ??= context.SemanticPreparation.Take();
                if (session == null)
                {
                    var model = modelProvider.EnsureAvailable(context.Cancellation,
                        message => context.ReportProgress(progressStage, message), plan.Model);
                    session = segmenter.Open(model, backend, plan.Model);
                }
            }

            context.ReportProgress(progressStage, $"Detecting {labels} locally · {photo.Name}");
            return session.Segment(context.Store.PathFor(photo.Source), photo.Id, plan, context.Cancellation, camera);
        }
    }

    private void ReportPurpose(RunContext context, string progressStage, string labels)
    {
        if (progressStage == "matching")
        {
            context.ReportProgress(progressStage, "Checking saved photo classifications to exclude vegetation from matching.");
            return;
        }

        var settings = context.Run.Snapshot.Settings;
        var reasons = new List<string>();
        if (settings.DepthSuppressSky)
        {
            reasons.Add("Exclude sky from depth");
        }

        if (settings.TextureSuppressSky && context.Run.Target is "texture" or "export")
        {
            reasons.Add("Reduce sky colour bleed");
        }

        if (settings.RecoverCliffDepth)
        {
            reasons.Add("Recover missing cliff detail");
        }

        if (settings.OptimiseVegetation)
        {
            reasons.Add("Optimise vegetation");
        }

        context.ReportProgress("depth", $"Checking saved {labels} classifications for: {string.Join(", ", reasons)}. Only photos without compatible saved results need local model processing.");
    }
}
