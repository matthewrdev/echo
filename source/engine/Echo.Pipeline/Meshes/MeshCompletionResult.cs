using Echo.Models;
using Echo.Meshing.Repair;

namespace Echo.Pipeline.Meshes;

internal sealed record MeshCompletionResult(
    Surface Surface,
    bool Completed,
    int RejectedBefore,
    int RejectedAfter,
    int BoundaryRemovedFaces,
    SurfaceIslandTrimResult? Trimming);
