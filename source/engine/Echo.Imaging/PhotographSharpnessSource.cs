using Echo.Models;
using SkiaSharp;

namespace Echo.Imaging;

public sealed class PhotographSharpnessSource : IPhotographSharpnessSource
{
    private readonly IRasterImageService images;

    public PhotographSharpnessSource(IRasterImageService images)
    {
        this.images = images;
    }

    public PhotographSharpnessMap Read(string path, CancellationToken cancellation)
    {
        using var bitmap = images.Decode(path);
        return Measure(bitmap, cancellation);
    }

    public PhotographSharpnessMap Measure(SKBitmap bitmap, CancellationToken cancellation)
    {
        var pixels = images.BorrowPixels(bitmap, out var swap);
        var stride = bitmap.Width;
        const int tile = 64;
        var rows = bitmap.Height;
        var width = (stride + tile - 1) / tile;
        var height = (rows + tile - 1) / tile;
        var values = GC.AllocateUninitializedArray<float>(width * height);
        for (var row = 0; row < height; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var column = 0; column < width; column++)
            {
                var fine = 0.0;
                var coarse = 0.0;
                var samples = 0;
                var endY = Math.Min(rows - 4, (row + 1) * tile);
                var endX = Math.Min(stride - 4, (column + 1) * tile);
                for (var y = Math.Max(4, row * tile); y < endY; y += 4)
                {
                    for (var x = Math.Max(4, column * tile); x < endX; x += 4)
                    {
                        var index = y * stride + x;
                        var dx = Gray(pixels[index + 1], swap) - Gray(pixels[index - 1], swap);
                        var dy = Gray(pixels[index + stride], swap) - Gray(pixels[index - stride], swap);
                        var cx = Gray(pixels[index + 4], swap) - Gray(pixels[index - 4], swap);
                        var cy = Gray(pixels[index + 4 * stride], swap) - Gray(pixels[index - 4 * stride], swap);
                        fine += dx * dx + dy * dy;
                        coarse += cx * cx + cy * cy;
                        samples++;
                    }
                }

                // Compare short and long scale contrast, not brightness or total
                // contrast. Weakly textured regions provide no reliable focus evidence.
                // The bounded penalty cannot outweigh visibility or the resolution floor.
                var informative = samples > 0 && coarse / samples > .0004;
                var ratio = informative ? fine / Math.Max(coarse, 1e-12) : .3;
                values[row * width + column] = (float)(.7 + .3 * Math.Clamp((ratio - .065) / .235, 0, 1));
            }
        }

        GC.KeepAlive(bitmap);
        return new PhotographSharpnessMap(width, height, values);
    }

    // The sharpness stencil touches only a fraction of the source. Preserve Gray's
    // arithmetic without constructing a second, full-resolution image.
    private float Gray(SKColor colour, bool swap)
    {
        var red = swap ? colour.Blue : colour.Red;
        var blue = swap ? colour.Red : colour.Blue;
        return (.299f * red + .587f * colour.Green + .114f * blue) / 255;
    }
}
