namespace Echo.Geometry;

public static class TriangleGeometryIntersection
{
    // Boundary contact is allowed. Interior overlap and crossings are not.
    public static bool Intersects(TriangleGeometry first, TriangleGeometry second)
    {
        return Intersects(new PreparedTriangle(first), new PreparedTriangle(second));
    }

    public static bool Intersects(in PreparedTriangle left, in PreparedTriangle right)
    {
        var first = left.Geometry;
        var second = right.Geometry;
        var firstAB = left.AB;
        var firstAC = left.AC;
        var secondAB = right.AB;
        var secondAC = right.AC;
        var normal = left.Normal;
        var otherNormal = right.Normal;
        var coplanar = normal.Cross(otherNormal).Length < 1e-8
            && Math.Abs(normal.Dot(second.A - first.A)) < 1e-8;
        if (coplanar)
        {
            return OverlapsInPlane(first, second, normal);
        }

        return Crosses(first.A, first.B, second.A, secondAB, secondAC)
            || Crosses(first.B, first.C, second.A, secondAB, secondAC)
            || Crosses(first.C, first.A, second.A, secondAB, secondAC)
            || Crosses(second.A, second.B, first.A, firstAB, firstAC)
            || Crosses(second.B, second.C, first.A, firstAB, firstAC)
            || Crosses(second.C, second.A, first.A, firstAB, firstAC);
    }

    private static bool OverlapsInPlane(TriangleGeometry first, TriangleGeometry second, V3 normal)
    {
        ReadOnlySpan<V3> a = [first.A, first.B, first.C];
        ReadOnlySpan<V3> b = [second.A, second.B, second.C];
        for (var shape = 0; shape < 2; shape++)
        {
            var points = shape == 0 ? a : b;
            for (var edge = 0; edge < 3; edge++)
            {
                var axis = normal.Cross(points[(edge + 1) % 3] - points[edge]).Unit;
                var lowA = Math.Min(axis.Dot(a[0]), Math.Min(axis.Dot(a[1]), axis.Dot(a[2])));
                var highA = Math.Max(axis.Dot(a[0]), Math.Max(axis.Dot(a[1]), axis.Dot(a[2])));
                var lowB = Math.Min(axis.Dot(b[0]), Math.Min(axis.Dot(b[1]), axis.Dot(b[2])));
                var highB = Math.Max(axis.Dot(b[0]), Math.Max(axis.Dot(b[1]), axis.Dot(b[2])));
                if (Math.Min(highA, highB) - Math.Max(lowA, lowB) <= 1e-8)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool Crosses(V3 start, V3 end, V3 origin, V3 edgeA, V3 edgeB)
    {
        var direction = end - start;
        var cross = direction.Cross(edgeB);
        var determinant = edgeA.Dot(cross);
        if (Math.Abs(determinant) < 1e-12)
        {
            return false;
        }

        var offset = start - origin;
        var q = offset.Cross(edgeA);
        var depth = edgeB.Dot(q) / determinant;
        if (depth is not (> 1e-8 and < 1 - 1e-8))
        {
            return false;
        }

        var u = offset.Dot(cross) / determinant;
        var v = direction.Dot(q) / determinant;
        return u >= -1e-8 && v >= -1e-8 && u + v <= 1 + 1e-8;
    }
}
