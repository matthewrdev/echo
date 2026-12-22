using Echo.Models;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Semantics;

public interface ISceneSemanticArtifacts
{
    void PrepareForDepth(RunContext context);
    IReadOnlyDictionary<string, SemanticMap> Build(RunContext context, IReadOnlyList<Photo> images,
        string progressStage = "depth", Action<SemanticMap>? onClassified = null, ReconstructionScene? scene = null);
}
