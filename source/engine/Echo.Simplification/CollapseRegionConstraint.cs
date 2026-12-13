using Echo.Geometry;

namespace Echo.Simplification;

internal readonly record struct CollapseRegionConstraint(int Axis, double Minimum, double Maximum,
    double InteriorMinimum, double InteriorMaximum, MutableTriangleIndex Boundary)
{
    public bool Contains(V3 position)
    {
        var coordinate = Axis == 0 ? position.X : Axis == 1 ? position.Y : position.Z;
        return coordinate >= Minimum && coordinate <= Maximum;
    }

    public bool MayTouchBoundary(TriangleGeometry triangle)
    {
        var low = triangle.Minimum;
        var high = triangle.Maximum;
        var minimum = Axis == 0 ? low.X : Axis == 1 ? low.Y : low.Z;
        var maximum = Axis == 0 ? high.X : Axis == 1 ? high.Y : high.Z;
        return minimum <= InteriorMinimum + 1e-8 || maximum >= InteriorMaximum - 1e-8;
    }
}
