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
