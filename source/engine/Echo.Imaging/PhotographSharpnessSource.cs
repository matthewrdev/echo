using Echo.Models;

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
        var pixels = images.Gray(bitmap);
        const int tile = 64;
        var width = (bitmap.Width + tile - 1) / tile;
        var height = (bitmap.Height + tile - 1) / tile;
        var values = new float[width * height];
        for (var row = 0; row < height; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var column = 0; column < width; column++)
            {
                var fine = 0.0;
                var coarse = 0.0;
                var samples = 0;
                for (var y = Math.Max(4, row * tile); y < Math.Min(bitmap.Height - 4, (row + 1) * tile); y += 4)
                {
                    for (var x = Math.Max(4, column * tile); x < Math.Min(bitmap.Width - 4, (column + 1) * tile); x += 4)
                    {
                        var index = y * bitmap.Width + x;
                        var dx = pixels[index + 1] - pixels[index - 1];
                        var dy = pixels[index + bitmap.Width] - pixels[index - bitmap.Width];
                        var cx = pixels[index + 4] - pixels[index - 4];
                        var cy = pixels[index + 4 * bitmap.Width] - pixels[index - 4 * bitmap.Width];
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

        return new PhotographSharpnessMap(width, height, values);
    }
}
