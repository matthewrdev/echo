using Echo.Models;

namespace Echo.SceneSemantics;

public readonly record struct SemanticInferencePlan
{
    public SemanticInferencePlan(Settings settings)
    {
        Mode = settings.SemanticMode;
        ResolutionDivisor = Mode == SemanticMode.SinglePass ? 0 : settings.SemanticResolutionDivisor;
        RefineMaterials = settings.OptimiseVegetation || settings.RecoverCliffDepth || settings.ExcludeVegetationFromMatching;
    }

    public SemanticMode Mode
    {
        get;
    }
    public int ResolutionDivisor
    {
        get;
    }
    public bool RefineMaterials
    {
        get;
    }

    // A full tiled sky map never reads the whole-photo rock prediction.
    // Keep the reduced result out of both caches when a material consumer is active.
    public bool FullSkyOnly => Mode == SemanticMode.Full && !RefineMaterials;

    public bool HybridSky => Mode == SemanticMode.Hybrid && !RefineMaterials;

    public SemanticModelKind Model => Mode == SemanticMode.OptimisedSky && !RefineMaterials
        ? SemanticModelKind.Sky : SemanticModelKind.Scene;

    public bool UsesAlignment => HybridSky || Model == SemanticModelKind.Sky;

    public string CacheVersion => FullSkyOnly ? "echo-semantic-full-sky-v1" : AlgorithmVersion;

    // Reuse raw masks across runs only when the horizon test sees identical
    // camera rays. Triangulation corrections stay in the alignment checkpoint.
    public string PhotoCacheVersion(CameraPose? camera)
    {
        if (Model != SemanticModelKind.Sky || camera?.Rotation is not { Length: 9 } rotation)
        {
            return CacheVersion;
        }

        return FormattableString.Invariant($"{CacheVersion}/{camera.FocalPixels:R}/{rotation[3]:R}/{rotation[4]:R}/{rotation[5]:R}");
    }

    public string AlgorithmVersion => Mode switch
    {
        SemanticMode.Full => "echo-semantic-upernet3-tiled-green",
        SemanticMode.SinglePass => "echo-semantic-single-512-v1",
        SemanticMode.Lightweight or SemanticMode.Hybrid or SemanticMode.OptimisedSky when RefineMaterials => "echo-semantic-adaptive-materials-v1",
        SemanticMode.OptimisedSky => "echo-semantic-optimised-sky-v1",
        SemanticMode.Hybrid => "echo-semantic-hybrid-sky-v1",
        SemanticMode.Lightweight => "echo-semantic-adaptive-sky-v2",
        _ => throw new InvalidOperationException("Classification is disabled.")
    };
}
