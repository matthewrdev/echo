using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Storage.Resources;
using Echo.Meshing.Visibility;

namespace Echo.Pipeline.Meshes;

internal sealed record MeshPreparation(
    RunContext Context,
    MeshStageInputs Inputs,
    MeshDepthContext Depth,
    MeshGeometryBuffers Buffers,
    WorkBuffers? Work,
    IReadOnlyDictionary<string, SemanticMap> Semantics,
    double VoxelSize,
    MeshProgress Progress,
    string Directory);
