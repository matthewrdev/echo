using Echo.Geometry;

namespace Echo.Optimization;

internal static class BundleMatrix
{
    public static void Multiply(ReadOnlySpan<double> matrix, ReadOnlySpan<double> vector, Span<double> result)
    {
        for (var row = 0; row < 3; row++)
        {
            result[row] = matrix[row * 3] * vector[0] + matrix[row * 3 + 1] * vector[1] + matrix[row * 3 + 2] * vector[2];
        }
    }

    public static double[] Rotation(V3 rotationVector)
    {
        var angle = rotationVector.Length;
        if (angle < 1e-12)
        {
            return [1, 0, 0, 0, 1, 0, 0, 0, 1];
        }

        var n = rotationVector / angle;
        var c = Math.Cos(angle);
        var s = Math.Sin(angle);
        var t = 1 - c;
        return
        [
            c + n.X * n.X * t, n.X * n.Y * t - n.Z * s, n.X * n.Z * t + n.Y * s,
            n.Y * n.X * t + n.Z * s, c + n.Y * n.Y * t, n.Y * n.Z * t - n.X * s,
            n.Z * n.X * t - n.Y * s, n.Z * n.Y * t + n.X * s, c + n.Z * n.Z * t
        ];
    }
}
