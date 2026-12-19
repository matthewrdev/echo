using Echo.Geometry;
using Echo.Meshing;
using Echo.Models;
using SkiaSharp;

namespace Echo.Texturing;

internal sealed class SurfaceColourSampler
{
    private readonly Surface source;
    private readonly IList<double[]> uvs;
    private readonly SKColor[] pixels;
    private readonly int width;
    private readonly int height;
    private readonly IMeshRaycaster index;

    internal SurfaceColourSampler(Surface source, IList<double[]> uvs, SKBitmap texture, IMeshRaycaster index)
    {
        this.source = source;
        this.uvs = uvs;
        this.index = index;
        pixels = texture.Pixels;
        width = texture.Width;
        height = texture.Height;
    }

    internal SKColor Sample(V3 point, V3 normal, double radius)
    {
        // Prefer a nearby surface facing the same way, particularly on thin overhangs.
        var hit = index.Nearest(point, radius, normal);
        if (hit.Face < 0)
        {
            hit = index.Nearest(point, double.PositiveInfinity);
        }

        if (hit.Face < 0)
        {
            throw new EchoException("No source surface for texture transfer.");
        }

        var face = source.Faces[hit.Face];
        var a = new V3(source.Vertices[face[0]]);
        var ab = new V3(source.Vertices[face[1]]) - a;
        var ac = new V3(source.Vertices[face[2]]) - a;
        var p = hit.Position - a;
        var cross = ab.Cross(ac);
        var denominator = cross.Dot(cross);
        var b = denominator > 0 ? p.Cross(ac).Dot(cross) / denominator : 0;
        var c = denominator > 0 ? ab.Cross(p).Dot(cross) / denominator : 0;
        var uv0 = uvs[face[0]];
        var uv1 = uvs[face[1]];
        var uv2 = uvs[face[2]];
        var u = uv0[0] * (1 - b - c) + uv1[0] * b + uv2[0] * c;
        var v = uv0[1] * (1 - b - c) + uv1[1] * b + uv2[1] * c;
        return Bilinear(u, v);
    }

    private SKColor Bilinear(double u, double v)
    {
        var x = Math.Clamp(u * width - .5, 0, width - 1);
        var y = Math.Clamp(v * height - .5, 0, height - 1);
        var left = (int)x;
        var right = Math.Min(left + 1, width - 1);
        var top = (int)y * width;
        var bottom = Math.Min(top + width, pixels.Length - width);
        var first = Blend(pixels[top + left], pixels[top + right], x - left);
        var second = Blend(pixels[bottom + left], pixels[bottom + right], x - left);
        return Blend(first, second, y - (int)y);
    }

    private SKColor Blend(SKColor a, SKColor b, double t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t + .5),
        (byte)(a.Green + (b.Green - a.Green) * t + .5),
        (byte)(a.Blue + (b.Blue - a.Blue) * t + .5));
}
