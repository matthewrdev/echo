namespace Echo.Geometry;

// The three vectors occupy the same space as the source triangle. Keep the
// unscaled sum to preserve the exact median comparisons on every split axis.
internal readonly record struct CollisionBuildTriangle(V3 Low, V3 High, V3 Sum)
{
    public CollisionBuildTriangle(in TriangleGeometry triangle)
        : this(triangle.Minimum, triangle.Maximum, triangle.A + triangle.B + triangle.C)
    {
    }
}
