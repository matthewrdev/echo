using Echo.Geometry;
using Echo.Texturing.Rasterization;
using SkiaSharp;

namespace Echo.Texturing.Seams;

// Both cameras sample the same tangent plane. Reject patches which touch
// the sky mask, leave the photograph or collapse under foreshortening.
internal sealed class SeamPatch
{
    private const int Radius = 8;
    private const int Size = 2 * Radius + 1;
    private const int Search = 3;
    private readonly byte[] values = new byte[Size * Size];
    private V3 horizontal;
    private V3 vertical;
    private V3 parallax;

    public bool Capture(CameraProjector camera, V3 centre, V3 u, V3 v, ReadOnlySpan<SKColor> pixels,
        int width, int height, TextureSkyGuard? guard)
    {
        if (camera.Project(centre) is not { } origin)
        {
            return false;
        }

        if (camera.Project(centre + u) is not { } right || camera.Project(centre + v) is not { } down)
        {
            return false;
        }

        horizontal = new V3(right.X - origin.X, right.Y - origin.Y, 0);
        vertical = new V3(down.X - origin.X, down.Y - origin.Y, 0);
        var area = horizontal.Cross(vertical).Length;
        var length = Math.Max(horizontal.Length, vertical.Length);
        if (area < .4 * length * length || length is < .65 or > 3)
        {
            return false;
        }

        // Express the image derivative along the surface normal in the
        // same tangent coordinates used for photometric correspondence.
        var step = u.Cross(v).Unit * u.Length;
        if (camera.Project(centre + step) is { } offset)
        {
            var normal = offset - origin;
            var determinant = horizontal.Cross(vertical).Z;
            parallax = new V3(normal.Cross(vertical).Z / determinant, horizontal.Cross(normal).Z / determinant, 0);
        }

        var index = 0;
        for (var y = -Radius; y <= Radius; y++)
        {
            for (var x = -Radius; x <= Radius; x++)
            {
                var p = origin + horizontal * x + vertical * y;
                var insideX = p.X >= 0 && p.X < width - 1;
                var insideY = p.Y >= 0 && p.Y < height - 1;
                if (!insideX || !insideY)
                {
                    return false;
                }

                var sx = p.X;
                var sy = p.Y;
                if (guard != null && (!guard.TryAdjust(ref sx, ref sy) || sx != p.X || sy != p.Y))
                {
                    return false;
                }

                var colour = TextureSampling.Bilinear(pixels, width, height, sx, sy);
                values[index++] = (byte)((colour.Red + colour.Green * 2 + colour.Blue) / 4);
            }
        }

        return true;
    }

    public V3 Project(V3 shift) => horizontal * shift.X + vertical * shift.Y;

    public V3 ParallaxCentre(SeamPatch other, V3 delta)
    {
        // Fit one regularized normal offset for both views. Keep the
        // residual in the tangent plane and only adjust bake coordinates.
        var baseline = other.parallax - parallax;
        var magnitude = baseline.Dot(baseline);
        if (magnitude < .04)
        {
            return default;
        }

        var height = Math.Clamp(delta.Dot(baseline) / (magnitude + .25), -1, 1);
        var correction = (parallax + other.parallax) * (.5 * height);
        return correction.Length <= 1 ? correction : correction.Unit;
    }

    public V3? Match(SeamPatch other)
    {
        var best = -1d;
        var dx = 0;
        var dy = 0;
        const int side = 2 * Search + 1;
        Span<double> scores = stackalloc double[side * side];
        for (var y = -Search; y <= Search; y++)
        {
            for (var x = -Search; x <= Search; x++)
            {
                var score = Correlation(other, x, y);
                scores[(y + Search) * side + x + Search] = score;
                if (score > best)
                {
                    best = score;
                    dx = x;
                    dy = y;
                }
            }
        }

        var boundary = Math.Abs(dx) == Search || Math.Abs(dy) == Search;
        if (boundary || best < .8)
        {
            return null;
        }

        for (var i = 0; i < scores.Length; i++)
        {
            var separate = Math.Abs(i % side - Search - dx) > 1 || Math.Abs(i / side - Search - dy) > 1;
            if (separate && scores[i] > best - .08)
            {
                return null;
            }
        }

        double Refine(double left, double right) =>
            .5 * (right - left) / Math.Max(1e-8, 2 * best - left - right);

        var peak = (dy + Search) * side + dx + Search;
        return new V3(dx + Refine(scores[peak - 1], scores[peak + 1]),
            dy + Refine(scores[peak - side], scores[peak + side]), 0);
    }

    private double Correlation(SeamPatch other, int dx, int dy)
    {
        const int extent = Radius - Search;
        const int count = (2 * extent + 1) * (2 * extent + 1);
        double a = 0;
        double b = 0;
        double aa = 0;
        double bb = 0;
        double ab = 0;
        for (var y = -extent; y <= extent; y++)
        {
            for (var x = -extent; x <= extent; x++)
            {
                var i = (Radius + y) * Size + Radius + x;
                var p = values[i];
                var q = other.values[i + dy * Size + dx];
                a += p;
                b += q;
                aa += p * p;
                bb += q * q;
                ab += p * q;
            }
        }

        var va = aa - a * a / count;
        var vb = bb - b * b / count;
        return Math.Min(va, vb) < 64 * count ? -1 : (ab - a * b / count) / Math.Sqrt(va * vb);
    }
}
