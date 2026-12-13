using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Echo.Models;

namespace Echo.Mobile;

public static class MobileCacheFingerprint
{
    public static string Feature(MobilePhotoInput photo, MobileProcessingSettings settings, string pixels)
    {
        return Hash(FormattableString.Invariant($"features-1:{photo.Id}:{pixels}:{photo.Width}:{photo.Height}:{settings.FeatureLimit}"));
    }

    public static string Pair(string first, string second, MobileProcessingSettings settings)
    {
        return Hash(FormattableString.Invariant($"matches-1:{first}:{second}:{settings.MatchRatioThreshold:R}:{settings.MatchDistanceThreshold:R}"));
    }

    public static string Alignment(MobileProcessingSettings settings)
    {
        return Hash(FormattableString.Invariant($"alignment-10:{settings.SmartLinking}:{settings.LocalReconstruction}:{settings.BundleIterations}:{settings.PairWindow}:{settings.MatchAllPairs}:{settings.MatchRatioThreshold:R}:{settings.MatchDistanceThreshold:R}"));
    }

    public static string Photo(MobilePhotoInput photo, string featureKey)
    {
        return Hash(featureKey + JsonSerializer.Serialize(photo, MobileJsonContext.Default.MobilePhotoInput));
    }

    public static string Scene(ReconstructionScene scene)
    {
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        JsonSerializer.Serialize(stream, scene, MobileJsonContext.Default.ReconstructionScene);
        stream.FlushFinalBlock();
        return Convert.ToHexStringLower(hash.Hash!);
    }

    public static string Depth(MobileAlignmentRequest request, string sceneKey, IReadOnlyDictionary<string, string> featureKeys)
    {
        var settings = request.Settings;
        var parameters = FormattableString.Invariant($"depth-1:{sceneKey}:{settings.DepthWidth}:{settings.DepthPlanes}:{settings.DepthRefinementSamples}:{settings.DepthNeighbours}:{settings.DepthRangeAutomatic}:{settings.DepthNear:R}:{settings.DepthFar:R}");
        // The whole scene is deliberately included: automatic ranges and neighbour
        // selection depend on the refined cameras and sparse points, not just the reference pose.
        var inputs = string.Join("|", request.Photos.Select(photo => Photo(photo, featureKeys[photo.Id])));
        return Hash(parameters + inputs);
    }

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
