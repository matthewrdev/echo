using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

internal static class TexturePatternCapture
{
    internal static TextureIslandPattern Capture(SKBitmap bitmap, TexturePatch patch)
    {
        using var atlas = new AtlasPixelReader(bitmap);
        var bounds = patch.AtlasBounds;
        var left = Math.Clamp((int)Math.Floor(bounds.Left - 0.5), 0, atlas.Width - 1);
        var top = Math.Clamp((int)Math.Floor(bounds.Top - 0.5), 0, atlas.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling(bounds.Right - 0.5), left, atlas.Width - 1);
        var bottom = Math.Clamp((int)Math.Ceiling(bounds.Bottom - 0.5), top, atlas.Height - 1);
        var width = right - left + 1;
        var height = bottom - top + 1;
        var pixels = new SKColor[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                pixels[y * width + x] = atlas.GetPixel(left + x, top + y);
            }
        }

        return new TextureIslandPattern(pixels, width, height, bounds.Left - 0.5 - left, bounds.Top - 0.5 - top,
            bounds.Width, bounds.Height);
    }
}
