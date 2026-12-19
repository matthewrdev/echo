using Echo.Geometry;

namespace Echo.Texturing;

internal readonly struct AtlasTriangle
{
    private readonly V3 a;
    private readonly V3 b;
    private readonly V3 c;
    private readonly double determinant;

    internal AtlasTriangle(double[] first, double[] second, double[] third, int size)
    {
        a = new V3(first[0] * size, first[1] * size, 0);
        b = new V3(second[0] * size, second[1] * size, 0);
        c = new V3(third[0] * size, third[1] * size, 0);
        determinant = (b - a).Cross(c - a).Z;
    }

    internal V3 Weights(double x, double y)
    {
        var p = new V3(x, y, 0);
        var v = (p - a).Cross(c - a).Z / determinant;
        var w = (b - a).Cross(p - a).Z / determinant;
        if (v >= 0 && w >= 0 && v + w <= 1)
        {
            return new V3(1 - v - w, v, w);
        }

        // Extend chart colours into the gutter from the nearest edge.
        var ab = Project(p, a, b);
        var bc = Project(p, b, c);
        var ca = Project(p, c, a);
        var d0 = Distance(p, a + (b - a) * ab);
        var d1 = Distance(p, b + (c - b) * bc);
        var d2 = Distance(p, c + (a - c) * ca);
        if (d0 <= d1 && d0 <= d2)
        {
            return new V3(1 - ab, ab, 0);
        }

        return d1 < d2 ? new V3(0, 1 - bc, bc) : new V3(ca, 0, 1 - ca);
    }

    internal void Claim(int owner, int size, int gutter, int[] owners, float[] distances)
    {
        var left = Math.Max(0, (int)Math.Min(a.X, Math.Min(b.X, c.X)) - gutter);
        var right = Math.Min(size - 1, (int)Math.Max(a.X, Math.Max(b.X, c.X)) + gutter);
        var top = Math.Max(0, (int)Math.Min(a.Y, Math.Min(b.Y, c.Y)) - gutter);
        var bottom = Math.Min(size - 1, (int)Math.Max(a.Y, Math.Max(b.Y, c.Y)) + gutter);
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var offset = y * size + x;
                var weights = Weights(x + .5, y + .5);
                var nearest = a * weights.X + b * weights.Y + c * weights.Z;
                var distance = Distance(new V3(x + .5, y + .5, 0), nearest);
                if (distance < distances[offset] && distance <= (gutter + .5) * (gutter + .5))
                {
                    distances[offset] = (float)distance;
                    owners[offset] = owner;
                }
            }
        }
    }

    private double Project(V3 point, V3 start, V3 end)
    {
        var edge = end - start;
        return Math.Clamp((point - start).Dot(edge) / Math.Max(edge.Dot(edge), 1e-30), 0, 1);
    }

    private double Distance(V3 p, V3 q) => (p - q).Dot(p - q);
}
