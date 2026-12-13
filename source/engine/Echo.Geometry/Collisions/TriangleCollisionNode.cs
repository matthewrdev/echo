namespace Echo.Geometry;

internal readonly record struct TriangleCollisionNode(V3 Minimum, V3 Maximum, int Start, int Count, int Left, int Right, int Parent);
