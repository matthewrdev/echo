using Echo.Models;

namespace Echo.Pipeline.Semantics;

internal static class SemanticRequirements
{
    public static bool ForDepth(Settings settings, string target)
    {
        var textureSky = settings.TextureSuppressSky && target is "texture" or "export";
        var materials = settings.OptimiseVegetation || settings.RecoverCliffDepth;
        return settings.DepthSuppressSky || materials || textureSky;
    }
}
