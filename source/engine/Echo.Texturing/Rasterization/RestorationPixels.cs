using System.Runtime.InteropServices;
using Echo.Geometry;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

// RestorationImageCache decodes packed BGRA. A view is valid until the next
// cache lookup, which may evict this bitmap.
internal readonly ref struct RestorationPixels
{
    private readonly SKBitmap bitmap;
    private readonly ReadOnlySpan<SKColor> pixels;
    private readonly int width;
    private readonly int height;
    private readonly int originalWidth;
    private readonly int originalHeight;

    public RestorationPixels(SKBitmap bitmap, RestorationPhoto photo)
    {
        this.bitmap = bitmap;
        pixels = MemoryMarshal.Cast<byte, SKColor>(bitmap.GetPixelSpan());
        width = bitmap.Width;
        height = bitmap.Height;
        originalWidth = photo.Photo.Width;
        originalHeight = photo.Photo.Height;
    }

    public V3 Colour(V3 projected)
    {
        var colour = TextureSampling.Bilinear(pixels, width, height,
            projected.X * width / originalWidth, projected.Y * height / originalHeight);
        return new V3(colour.Red, colour.Green, colour.Blue);
    }

    public double Contrast(V3 projected)
    {
        var dx = 2.0 * originalWidth / width;
        var dy = 2.0 * originalHeight / height;
        var horizontal = Colour(projected + new V3(dx, 0, 0)) - Colour(projected - new V3(dx, 0, 0));
        var vertical = Colour(projected + new V3(0, dy, 0)) - Colour(projected - new V3(0, dy, 0));
        return Math.Abs(RestorationSampling.Luminance(horizontal)) + Math.Abs(RestorationSampling.Luminance(vertical));
    }

    public void Dispose() => GC.KeepAlive(bitmap);
}
