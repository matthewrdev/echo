using Echo.Geometry;

namespace Echo.Fusion;

internal readonly record struct PreparedFusionRay(V3 World, V3 Extent, double LongestAxis);
