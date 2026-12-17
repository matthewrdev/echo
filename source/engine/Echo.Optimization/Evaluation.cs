using Echo.Geometry;
using Echo.Models;

namespace Echo.Optimization;

internal sealed class Evaluation
{
    private ProjectionDerivatives derivatives;

    public double U
    {
        get; set;
    }
    public double V
    {
        get; set;
    }

    public Span<double> CameraU => derivatives[..6];
    public Span<double> CameraV => derivatives[6..12];
    public Span<double> PointU => derivatives[12..15];
    public Span<double> PointV => derivatives[15..18];

    public double FocalU
    {
        get; set;
    }
    public double FocalV
    {
        get; set;
    }

    public bool Project(in PreparedBundleCamera camera, V3 point)
    {
        var p = camera.Transform(point);
        if (p.Z <= .001)
        {
            return false;
        }

        var f = camera.Focal;
        var u = new V3(f / p.Z, 0, -f * p.X / (p.Z * p.Z));
        var v = new V3(0, f / p.Z, -f * p.Y / (p.Z * p.Z));
        Differentiate(camera, p, u, PointU, CameraU);
        Differentiate(camera, p, v, PointV, CameraV);

        FocalU = f * p.X / p.Z;
        FocalV = f * p.Y / p.Z;
        U = FocalU + camera.HalfWidth;
        V = FocalV + camera.HalfHeight;
        return true;
    }

    private void Differentiate(in PreparedBundleCamera camera, V3 p, V3 direction, Span<double> point, Span<double> pose)
    {
        point[0] = Product(direction, camera.XAxis);
        point[1] = Product(direction, camera.YAxis);
        point[2] = Product(direction, camera.ZAxis);
        pose[0] = -point[0];
        pose[1] = -point[1];
        pose[2] = -point[2];
        pose[3] = Product(direction, new V3(0, p.Z, -p.Y));
        pose[4] = Product(direction, new V3(-p.Z, 0, p.X));
        pose[5] = Product(direction, new V3(p.Y, -p.X, 0));
    }

    // Preserve the zero-initialised sum and all three products of the original Jacobian loops.
    private double Product(V3 direction, V3 axis) =>
        0.0 + direction.X * axis.X + direction.Y * axis.Y + direction.Z * axis.Z;

    public void ApplyLens(RadialLens lens, double focal, double scale, Span<double> ju, Span<double> jv)
    {
        // Before distortion the log-focal derivatives are the centred image coordinates.
        var x = FocalU;
        var y = FocalV;
        var square = focal * focal;
        var radius = (x * x + y * y) / square;
        var factor = lens.Scale(radius);
        var derivative = 2 * (lens.K1 + 2 * lens.K2 * radius) / square;
        var xx = factor + x * x * derivative;
        var xy = x * y * derivative;
        var yy = factor + y * y * derivative;
        Transform(CameraU, CameraV, xx, xy, yy);
        Transform(PointU, PointV, xx, xy, yy);

        ju[7] = x * scale * radius;
        jv[7] = y * scale * radius;
        ju[8] = ju[7] * radius;
        jv[8] = jv[7] * radius;
        U += x * (factor - 1);
        V += y * (factor - 1);
        FocalU *= factor;
        FocalV *= factor;
    }

    private void Transform(Span<double> u, Span<double> v, double xx, double xy, double yy)
    {
        for (var i = 0; i < u.Length; i++)
        {
            var original = u[i];
            u[i] = xx * original + xy * v[i];
            v[i] = xy * original + yy * v[i];
        }
    }
}
