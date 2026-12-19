using Echo.Meshing.Geometry;
using Echo.Geometry;

namespace Echo.Meshing;

public interface IMeshRaycaster : IDisposable
{
    SurfaceClosestPoint Nearest(V3 point, double maximumDistance, V3 facing = default);
    MeshRayHit? FirstHit(V3 origin, V3 direction, double minimumDepth = 1e-8);
}
