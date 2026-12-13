using Echo.Geometry;

namespace Echo.Simplification;

internal readonly record struct CollapseRegionBounds(int Start, int Count, V3 Minimum, V3 Maximum);
