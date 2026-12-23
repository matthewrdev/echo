using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing;

public interface ISurfaceDetailRefitter
{
    Surface FitDepth(Surface surface, MeshDepthContext depth, double voxel, double tolerance, CancellationToken cancellation, WorkBuffers? work = null);
    Surface Refit(Surface surface, Surface observed, double maximumDistance, CancellationToken cancellation, WorkBuffers? work = null);
    Surface Refit(Surface surface, ObservedSurfaceIndex observed, double maximumDistance, CancellationToken cancellation, WorkBuffers? work = null);
}
