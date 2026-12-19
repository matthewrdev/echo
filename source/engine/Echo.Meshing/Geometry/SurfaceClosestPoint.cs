using Echo.Geometry;

namespace Echo.Meshing.Geometry;

public readonly record struct SurfaceClosestPoint(
    V3 Position,
    V3 Normal,
    double DistanceSquared,
    int Face = -1);
