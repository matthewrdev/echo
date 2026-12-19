using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Meshes;

public interface IMeshPhotographRefiner
{
    IReadOnlyDictionary<string, PhotographSharpnessMap> Measure(RunContext context, ReconstructionScene scene, Action<OperationProgress> progress);

    void Refine(RunContext context, MeshStageInputs inputs, MeshDepthContext depth, string geometryDirectory,
        string directory, Action<OperationProgress> progress);
}
