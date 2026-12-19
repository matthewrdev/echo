using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Meshes;

internal interface IMeshSurfacePreparation
{
    void Prepare(RunContext context, MeshStageInputs inputs, string dir, MeshProgress progress);
}
