using Echo.Models;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Alignment;

internal interface IGuidedPairRecovery
{
    List<string> RecoverPairs(RunContext context, List<string> pairUnits, List<ImagePair>? pairs,
        Func<int, ImagePair> loadPair, AlignmentProgress progress, out GuidedPairCache? results);

    int ApplyRecoveredPairs(RunContext context, List<ImagePair> pairs, List<string> units, GuidedPairCache? results);
}
