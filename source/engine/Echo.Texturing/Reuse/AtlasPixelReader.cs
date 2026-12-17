using System.Runtime.InteropServices;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

// Borrow the atlas for a synchronous scan. Non-opaque pixels still go through
// Skia so premultiplication and colour conversions retain their original rules.
internal readonly ref struct AtlasPixelReader
{
    private readonly SKBitmap atlas;
    private readonly ReadOnlySpan<SKColor> pixels;
    private readonly bool swap;

    public AtlasPixelReader(SKBitmap atlas)
    {
        this.atlas = atlas;
        Width = atlas.Width;
        Height = atlas.Height;
        var type = atlas.ColorType;
        var packed = BitConverter.IsLittleEndian && atlas.RowBytes == Width * sizeof(uint);
        var supported = type is SKColorType.Bgra8888 or SKColorType.Rgba8888;
        if (packed && supported && (long)Width * Height <= int.MaxValue / sizeof(uint))
        {
            pixels = MemoryMarshal.Cast<byte, SKColor>(atlas.GetPixelSpan());
            swap = type == SKColorType.Rgba8888;
        }
    }

    public int Width
    {
        get;
    }
    public int Height
    {
        get;
    }

    public SKColor GetPixel(int x, int y)
    {
        if (!pixels.IsEmpty)
        {
            var colour = pixels[y * Width + x];
            if (colour.Alpha == 255)
            {
                return swap ? new SKColor(colour.Blue, colour.Green, colour.Red) : colour;
            }
        }

        return atlas.GetPixel(x, y);
    }

    public void Dispose() => GC.KeepAlive(atlas);
}
