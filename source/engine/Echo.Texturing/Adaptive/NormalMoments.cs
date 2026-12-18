using Echo.Geometry;

namespace Echo.Texturing.Adaptive;

// E[n], diagonal of E[n nᵀ] and its three independent off-diagonal entries.
internal readonly record struct NormalMoments(V3 Mean, V3 Diagonal, V3 Cross)
{
    public NormalMoments(V3 n) : this(n, new V3(n.X * n.X, n.Y * n.Y, n.Z * n.Z),
        new V3(n.X * n.Y, n.Y * n.Z, n.Z * n.X))
    {
    }

    public static NormalMoments operator +(NormalMoments a, NormalMoments b) =>
        new(a.Mean + b.Mean, a.Diagonal + b.Diagonal, a.Cross + b.Cross);

    public static NormalMoments operator /(NormalMoments value, double n) =>
        new(value.Mean / n, value.Diagonal / n, value.Cross / n);

    // The second principal deviation distinguishes curvature in two directions
    // from a cylinder, which can be unrolled without stretching.
    public double Deviation()
    {
        var centre = new NormalMoments(Mean);
        var diagonal = Diagonal - centre.Diagonal;
        var off = Cross - centre.Cross;
        var q = (diagonal.X + diagonal.Y + diagonal.Z) / 3;
        var d = diagonal - new V3(q, q, q);
        var scale = Math.Sqrt((d.Dot(d) + 2 * off.Dot(off)) / 6);
        if (scale <= 1e-15)
        {
            return Math.Sqrt(Math.Max(0, q));
        }

        var det = d.X * d.Y * d.Z + 2 * off.X * off.Y * off.Z
            - d.X * off.Y * off.Y - d.Y * off.Z * off.Z - d.Z * off.X * off.X;
        var angle = Math.Acos(Math.Clamp(det / (2 * scale * scale * scale), -1, 1)) / 3;
        var middle = q + 2 * scale * Math.Cos(angle - 2 * Math.PI / 3);
        return Math.Sqrt(Math.Max(0, middle));
    }
}
