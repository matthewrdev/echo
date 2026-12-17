using Echo.Geometry;
using Echo.Meshing;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

internal static class RestorationSampling
{
    public static bool Visible(RestorationPhoto photo, V3 point, IMeshRaycaster rays)
    {
        var direction = point - photo.Centre;
        var length = direction.Length;
        var hit = rays.FirstHit(photo.Centre, direction.Unit);
        return hit.HasValue && Math.Abs(hit.Value.Depth - length) <= Math.Max(1e-6, length * 1e-7);
    }

    public static double Luminance(V3 colour) => .2126 * colour.X + .7152 * colour.Y + .0722 * colour.Z;

    public static SKColor Pixel(V3 colour) => new(
        (byte)Math.Clamp(Math.Round(colour.X), 0, 255),
        (byte)Math.Clamp(Math.Round(colour.Y), 0, 255),
        (byte)Math.Clamp(Math.Round(colour.Z), 0, 255));
}
