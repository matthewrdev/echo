using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Pipeline.Meshes;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Tiles;

public interface ITileMeshProcessing
{
    void Write(RunContext context, string directory, Surface surface, MeshStageInputs inputs,
        MeshDepthContext depthContext, Action<OperationProgress>? progress = null, string? preparedMesh = null);
}
