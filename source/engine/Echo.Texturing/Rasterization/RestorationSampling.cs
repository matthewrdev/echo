using System.Runtime.InteropServices;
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

    public static V3 Colour(SKBitmap bitmap, RestorationPhoto photo, V3 projected)
    {
        var pixels = MemoryMarshal.Cast<byte, SKColor>(bitmap.GetPixelSpan());
        var colour = TextureSampling.Bilinear(pixels, bitmap.Width, bitmap.Height,
            projected.X * bitmap.Width / photo.Photo.Width, projected.Y * bitmap.Height / photo.Photo.Height);
        return new V3(colour.Red, colour.Green, colour.Blue);
    }

    public static double Contrast(SKBitmap bitmap, RestorationPhoto photo, V3 projected)
    {
        var dx = 2.0 * photo.Photo.Width / bitmap.Width;
        var dy = 2.0 * photo.Photo.Height / bitmap.Height;
        var horizontal = Colour(bitmap, photo, projected + new V3(dx, 0, 0)) - Colour(bitmap, photo, projected - new V3(dx, 0, 0));
        var vertical = Colour(bitmap, photo, projected + new V3(0, dy, 0)) - Colour(bitmap, photo, projected - new V3(0, dy, 0));
        return Math.Abs(Luminance(horizontal)) + Math.Abs(Luminance(vertical));
    }

    public static double Luminance(V3 colour) => .2126 * colour.X + .7152 * colour.Y + .0722 * colour.Z;

    public static SKColor Pixel(V3 colour) => new(
        (byte)Math.Clamp(Math.Round(colour.X), 0, 255),
        (byte)Math.Clamp(Math.Round(colour.Y), 0, 255),
        (byte)Math.Clamp(Math.Round(colour.Z), 0, 255));
}
