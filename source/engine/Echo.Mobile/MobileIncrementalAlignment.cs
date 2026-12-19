using Echo.Models;
using Echo.Reconstruction;

namespace Echo.Mobile;

public sealed class MobileIncrementalAlignment
{
    private readonly IMobileProcessingCache cache;
    private readonly IReconstructor reconstructor;
    private readonly IVisualReconstructor visual;

    public MobileIncrementalAlignment(IMobileProcessingCache cache, IReconstructor reconstructor, IVisualReconstructor visual)
    {
        this.cache = cache;
        this.reconstructor = reconstructor;
        this.visual = visual;
    }

    public MobileAlignmentResult Align(MobileAlignmentRequest request, ProjectData project, List<ImagePair> pairs,
        IReadOnlyDictionary<string, string> featureKeys, MobileReuseReport reuse, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        var current = new MobileAlignmentCheckpoint
        {
            SettingsKey = MobileCacheFingerprint.Alignment(request.Settings),
            PhotoOrder = request.Photos.Select(photo => photo.Id).ToList(),
            Photos = request.Photos.ToDictionary(photo => photo.Id, photo => MobileCacheFingerprint.Photo(photo, featureKeys[photo.Id]))
        };
        var previous = request.FinalRefinement ? null : cache.ReadAlignment(request);
        var inputsUnchanged = previous != null && previous.SettingsKey == current.SettingsKey
            && previous.Photos.All(photo => current.Photos.GetValueOrDefault(photo.Key) == photo.Value);
        var compatible = inputsUnchanged && previous!.PhotoOrder.SequenceEqual(
            current.PhotoOrder.Where(previous.Photos.ContainsKey));
        ReconstructionScene? scene = null;
        if (compatible)
        {
            scene = cache.Read<ReconstructionScene>(request, previous!.SceneKey);
            if (scene != null && previous.Photos.Count != current.Photos.Count)
            {
                var registered = scene.Cameras.Count;
                progress(new MobileJobStatus("running", $"Extending saved alignment · {registered} existing cameras", Stage: "alignment"));
                try
                {
                    scene = visual.TryExtend(project, pairs, scene, cancellation,
                        update => progress(new MobileJobStatus("alignment", update)));
                    var stable = scene?.Bundle is { FinalMedianError: <= 2.5 } && scene.Cameras.Count > registered;
                    if (!stable)
                    {
                        scene = null;
                    }
                    else
                    {
                        reuse.Alignment = "extended";
                    }
                }
                catch (EchoException error) when (error.ExitCode == 5)
                {
                    scene = null;
                }
            }
            else if (scene != null)
            {
                current.SceneKey = previous.SceneKey;
                reuse.Alignment = "reused";
                progress(new MobileJobStatus("running", $"Reused saved alignment · {scene.Cameras.Count} cameras", Stage: "alignment"));
            }
        }

        if (scene == null)
        {
            reuse.Alignment = request.FinalRefinement ? "refined" : "rebuilt";
            progress(new MobileJobStatus("running", request.FinalRefinement
                ? "Final refinement · rebuilding camera alignment from all selected photos"
                : "Building camera alignment · no compatible checkpoint", Stage: "alignment"));
            scene = reconstructor.Align(project, pairs, cancellation,
                progress: update => progress(new MobileJobStatus("alignment", update)));
        }

        cancellation.ThrowIfCancellationRequested();
        var saveCheckpoint = reuse.Alignment != "reused" && scene.Cameras.Count >= 3 && scene.Points.Count > 0;
        if (saveCheckpoint)
        {
            current.SceneKey = MobileCacheFingerprint.Scene(scene);
            cache.SaveAlignment(request, current, scene, cancellation);
        }
        return new MobileAlignmentResult(scene, current);
    }
}
