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

    public string AlgorithmVersion => Mode switch
    {
        SemanticMode.Full => "echo-semantic-upernet3-tiled-green",
        SemanticMode.SinglePass => "echo-semantic-single-512-v1",
        SemanticMode.Lightweight when RefineMaterials => "echo-semantic-adaptive-materials-v1",
        SemanticMode.Lightweight => "echo-semantic-adaptive-sky-v1",
        _ => throw new InvalidOperationException("Classification is disabled.")
    };
}
