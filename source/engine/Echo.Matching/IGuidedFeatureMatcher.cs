using Echo.Geometry;
using Echo.Models;

namespace Echo.Matching;

public interface IGuidedFeatureMatcher
{
    ImagePair? Recover(FeatureSet left, FeatureSet right, IReadOnlyList<Match> initialMatches, Settings settings,
        double thresholdPixels, CancellationToken cancellation, GuidedFeatureCache? cache = null,
        Action<string, double>? milliseconds = null, FundamentalMatrixEstimate? verifiedSeed = null);
}
