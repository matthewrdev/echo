using Echo.Models;

namespace Echo.Meshing.Repair;

public sealed record VegetationCanopyResult(Surface Surface, IReadOnlyList<bool> VegetationVertices,
    int RemovedFaces, int MergedVertices, int RejectedCells);
