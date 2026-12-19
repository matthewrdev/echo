using Echo.Models;
using Echo.Meshing.Repair;

namespace Echo.Pipeline.Meshes;

internal sealed record MeshVegetationResult(
    Surface Surface,
    int RemovedFaces,
    SurfaceHoleRepairResult HoleRepair,
    double CellSize,
    VegetationCanopyResult? Canopy);
