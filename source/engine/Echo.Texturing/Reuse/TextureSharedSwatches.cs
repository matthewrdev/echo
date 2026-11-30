using SkiaSharp;

namespace Echo.Texturing.Reuse;

internal static class TextureSharedSwatches
{
    public static long Paint(Span<SKColor> pixels, int size, IReadOnlyList<TextureSharedSwatch> swatches)
    {
        long painted = 0;
        foreach (var swatch in swatches)
        {
            var left = Math.Clamp((int)Math.Floor(swatch.Bounds.Left), 0, size);
            var right = Math.Clamp((int)Math.Ceiling(swatch.Bounds.Right), 0, size);
            var top = Math.Clamp((int)Math.Floor(swatch.Bounds.Top), 0, size);
            var bottom = Math.Clamp((int)Math.Ceiling(swatch.Bounds.Bottom), 0, size);
            for (var y = top; y < bottom; y++)
            {
                if (swatch.Pattern == null)
                {
                    pixels.Slice(y * size + left, right - left).Fill(swatch.Colour);
                    continue;
                }

                for (var x = left; x < right; x++)
                {
                    var u = (x + 0.5 - swatch.Bounds.Left) / swatch.Bounds.Width;
                    var v = (y + 0.5 - swatch.Bounds.Top) / swatch.Bounds.Height;
                    var source = TexturePatternTransform.Rotate(u, v, (4 - swatch.QuarterTurns) % 4);
                    pixels[y * size + x] = swatch.Pattern.Sample(source.X, source.Y);
                }
            }

            painted += (long)(right - left) * (bottom - top);
        }

        return painted;
    }
}
