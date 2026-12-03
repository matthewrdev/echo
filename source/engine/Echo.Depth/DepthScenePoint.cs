using Echo.Geometry;

namespace Echo.Depth;

internal readonly record struct DepthScenePoint(V3 Position, int ImageA, int ImageB);
