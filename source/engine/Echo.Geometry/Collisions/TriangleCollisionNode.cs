namespace Echo.Geometry;

// Scratch-only representation. A leaf stores a positive face count and an
// offset into the face order. An internal node stores a negative child count
// and the first of its consecutive child slots. Bounds stay double precision.
internal readonly record struct TriangleCollisionNode(V3 Minimum, V3 Maximum, int Start, int Count, int Parent, ulong Separation = 0)
{
    public bool IsLeaf => Count > 0;
    public int ChildCount => -Count;
}
