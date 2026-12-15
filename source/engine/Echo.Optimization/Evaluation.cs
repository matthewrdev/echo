using Echo.Geometry;
using Echo.Models;

namespace Echo.Optimization;

internal sealed class Evaluation
{
    public double U
    {
        get; set;
    }
    public double V
    {
        get; set;
    }
    public double[] CameraU { get; } = new double[6];
    public double[] CameraV { get; } = new double[6];
    public double[] PointU { get; } = new double[3];
    public double[] PointV { get; } = new double[3];
    public double FocalU
    {
        get; set;
    }
    public double FocalV
    {
        get; set;
    }

    public bool Project(Photo photo, CameraPose camera, V3 point)
    {
        var rotation = camera.Rotation;
        ReadOnlySpan<double> inverse = stackalloc double[9]
        {
            rotation[0], rotation[3], rotation[6],
            rotation[1], rotation[4], rotation[7],
            rotation[2], rotation[5], rotation[8]
        };
        var delta = point - new V3(camera.Centre);
        var p = new V3(
            inverse[0] * delta.X + inverse[1] * delta.Y + inverse[2] * delta.Z,
            inverse[3] * delta.X + inverse[4] * delta.Y + inverse[5] * delta.Z,
            inverse[6] * delta.X + inverse[7] * delta.Y + inverse[8] * delta.Z);
        if (p.Z <= .001)
        {
            return false;
        }

        var f = CameraGeometry.Focal(photo, camera);
        ReadOnlySpan<double> u = stackalloc double[3] { f / p.Z, 0, -f * p.X / (p.Z * p.Z) };
        ReadOnlySpan<double> v = stackalloc double[3] { 0, f / p.Z, -f * p.Y / (p.Z * p.Z) };
        var pu = PointU.AsSpan();
        var pv = PointV.AsSpan();
        pu.Clear();
        pv.Clear();
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                pu[i] += u[j] * inverse[j * 3 + i];
                pv[i] += v[j] * inverse[j * 3 + i];
            }
        }

        ReadOnlySpan<double> skew = stackalloc double[9] { 0, -p.Z, p.Y, p.Z, 0, -p.X, -p.Y, p.X, 0 };
        var cu = CameraU.AsSpan();
        var cv = CameraV.AsSpan();
        cu.Clear();
        cv.Clear();
        for (var i = 0; i < 3; i++)
        {
            cu[i] = -pu[i];
            cv[i] = -pv[i];
            for (var j = 0; j < 3; j++)
            {
                cu[i + 3] += u[j] * skew[j * 3 + i];
                cv[i + 3] += v[j] * skew[j * 3 + i];
            }
        }

        U = f * p.X / p.Z + photo.Width * .5;
        V = f * p.Y / p.Z + photo.Height * .5;
        FocalU = f * p.X / p.Z;
        FocalV = f * p.Y / p.Z;
        return true;
    }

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

    private void Transform(double[] u, double[] v, double xx, double xy, double yy)
    {
        for (var i = 0; i < u.Length; i++)
        {
            var original = u[i];
            u[i] = xx * original + xy * v[i];
            v[i] = xy * original + yy * v[i];
        }
    }
}
