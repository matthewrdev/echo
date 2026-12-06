using Echo.Models;
using Echo.Geometry;

namespace Echo.Meshing.Photographs;

internal static class FaceViewResolution
{
    public static double Density(DepthView view, Photo photo, V3 a, V3 b, V3 c)
        => Density(view, photo, a, b, c, (b - a).Cross(c - a).Length);

    public static double Density(DepthView view, Photo photo, V3 a, V3 b, V3 c, double surfaceArea)
        => Measure(view, photo, a, b, c, surfaceArea).Density;

    public static FaceViewFootprint Measure(DepthView view, Photo photo, V3 a, V3 b, V3 c, double surfaceArea,
        bool requireFullFootprint = true)
    {
        var first = view.Projection.Project(a);
        var second = view.Projection.Project(b);
        var third = view.Projection.Project(c);
        var projected = first.HasValue && second.HasValue && third.HasValue;
        var covered = requireFullFootprint
            ? Inside(first, photo) && Inside(second, photo) && Inside(third, photo)
            : projected && Inside(view.Projection.Project((a + b + c) / 3), photo);
        if (!covered)
        {
            return default;
        }

        if (!(surfaceArea > 0))
        {
            return default;
        }

        var u = second!.Value - first!.Value;
        var v = third!.Value - first.Value;
        // Express the photo projection in an orthonormal basis on the surface.
        // Area alone rewards a grazing image with many pixels along one axis
        // even when its other axis cannot resolve the photographed detail.
        var edge = b - a;
        var length = edge.Length;
        var x = edge.Dot(c - a) / length;
        var y = surfaceArea / length;
        var j00 = u.X / length;
        var j10 = u.Y / length;
        var j01 = (v.X - j00 * x) / y;
        var j11 = (v.Y - j10 * x) / y;
        var trace = j00 * j00 + j10 * j10 + j01 * j01 + j11 * j11;
        var determinant = j00 * j11 - j01 * j10;
        var squaredDeterminant = determinant * determinant;
        var maximum = .5 * (trace + Math.Sqrt(Math.Max(0, trace * trace - 4 * squaredDeterminant)));
        // det(J)^2 / largest eigenvalue avoids cancellation near grazing angles.
        var density = maximum > 0 ? squaredDeterminant / maximum : 0;
        var thirdEdge = v - u;
        var extent = Math.Max(u.X * u.X + u.Y * u.Y, Math.Max(v.X * v.X + v.Y * v.Y,
            thirdEdge.X * thirdEdge.X + thirdEdge.Y * thirdEdge.Y));
        return double.IsFinite(density) ? new FaceViewFootprint(density, extent > 1) : default;
    }

    private static bool Inside(V3? pixel, Photo photo)
    {
        if (!pixel.HasValue)
        {
            return false;
        }

        var insideX = pixel.Value.X >= 1 && pixel.Value.X < photo.Width - 1;
        var insideY = pixel.Value.Y >= 1 && pixel.Value.Y < photo.Height - 1;
        return insideX && insideY;
    }
}
