using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

internal static class TextureIslandClassifier
{
    public static TextureIslandColour? Measure(SKBitmap bitmap, TexturePatch patch, double scale, int variation,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var atlas = new AtlasPixelReader(bitmap);
        if (Math.Max(patch.Bounds.Width, patch.Bounds.Height) * scale <= 16)
        {
            return MeasureSmall(atlas, patch, scale, variation, cancellation);
        }

        // Inspect the actual triangle footprint and its bilinear filtering margin.
        // Bounding rectangles can contain unrelated islands packed into cavities.
        // A subpixel island still has a filtering footprint and consumes gutters.
        var mask = TextureMaskBuilder.Build(patch, scale, 1, 1, patch.QuarterTurns, cancellation);
        var originX = (int)Math.Floor(patch.AtlasBounds.Left) - 1;
        var originY = (int)Math.Floor(patch.AtlasBounds.Top) - 1;
        var minimum = new SKColor(255, 255, 255);
        var maximum = new SKColor(0, 0, 0);
        var samples = 0;
        foreach (var span in mask.Spans)
        {
            cancellation.ThrowIfCancellationRequested();
            var y = originY + span.Y;
            if (y < 0 || y >= atlas.Height)
            {
                continue;
            }

            var left = Math.Clamp(originX + span.Start, 0, atlas.Width);
            var right = Math.Clamp(originX + span.End, 0, atlas.Width);
            for (var x = left; x < right; x++)
            {
                samples++;
                var pixel = atlas.GetPixel(x, y);
                minimum = new SKColor(Math.Min(minimum.Red, pixel.Red), Math.Min(minimum.Green, pixel.Green), Math.Min(minimum.Blue, pixel.Blue));
                maximum = new SKColor(Math.Max(maximum.Red, pixel.Red), Math.Max(maximum.Green, pixel.Green), Math.Max(maximum.Blue, pixel.Blue));
                var detailed = maximum.Red - minimum.Red > variation || maximum.Green - minimum.Green > variation
                    || maximum.Blue - minimum.Blue > variation;
                if (detailed)
                {
                    return null;
                }
            }
        }

        return samples > 0 ? new TextureIslandColour(minimum, maximum) : null;
    }

    private static TextureIslandColour? MeasureSmall(AtlasPixelReader atlas, TexturePatch patch, double scale, int variation,
        CancellationToken cancellation)
    {
        // Tiny islands may occupy only a fraction of a texel. Compare the colours
        // actually sampled by their UVs, rather than unrelated gutter texels.
        // A half-texel lattice includes triangle edges as well as the interior.
        var minimum = new SKColor(255, 255, 255);
        var maximum = new SKColor(0, 0, 0);
        var steps = Math.Max(2, (int)Math.Ceiling(Math.Max(patch.Bounds.Width, patch.Bounds.Height) * scale * 2));
        foreach (var triangle in patch.Triangles)
        {
            cancellation.ThrowIfCancellationRequested();
            var a = patch.Coordinate(triangle[0], patch.QuarterTurns);
            var b = patch.Coordinate(triangle[1], patch.QuarterTurns);
            var c = patch.Coordinate(triangle[2], patch.QuarterTurns);
            for (var row = 0; row <= steps; row++)
            {
                for (var column = 0; column <= steps - row; column++)
                {
                    var u = (double)column / steps;
                    var v = (double)row / steps;
                    var x = patch.AtlasBounds.Left + (a.X + (b.X - a.X) * u + (c.X - a.X) * v) * scale;
                    var y = patch.AtlasBounds.Top + (a.Y + (b.Y - a.Y) * u + (c.Y - a.Y) * v) * scale;
                    var pixel = Sample(atlas, x - 0.5, y - 0.5);
                    minimum = new SKColor(Math.Min(minimum.Red, pixel.Red), Math.Min(minimum.Green, pixel.Green), Math.Min(minimum.Blue, pixel.Blue));
                    maximum = new SKColor(Math.Max(maximum.Red, pixel.Red), Math.Max(maximum.Green, pixel.Green), Math.Max(maximum.Blue, pixel.Blue));
                    if (Difference(minimum, maximum) > variation)
                    {
                        return null;
                    }
                }
            }
        }

        return patch.Triangles.Count > 0 ? new TextureIslandColour(minimum, maximum) : null;
    }

    private static SKColor Sample(AtlasPixelReader atlas, double x, double y)
    {
        x = Math.Clamp(x, 0, atlas.Width - 1);
        y = Math.Clamp(y, 0, atlas.Height - 1);
        var left = (int)x;
        var top = (int)y;
        var right = Math.Min(left + 1, atlas.Width - 1);
        var bottom = Math.Min(top + 1, atlas.Height - 1);
        var a = atlas.GetPixel(left, top);
        var b = atlas.GetPixel(right, top);
        var c = atlas.GetPixel(left, bottom);
        var d = atlas.GetPixel(right, bottom);
        var dx = x - left;
        var dy = y - top;
        byte Blend(byte aa, byte bb, byte cc, byte dd) => (byte)Math.Round(
            aa * (1 - dx) * (1 - dy) + bb * dx * (1 - dy) + cc * (1 - dx) * dy + dd * dx * dy);
        return new SKColor(Blend(a.Red, b.Red, c.Red, d.Red), Blend(a.Green, b.Green, c.Green, d.Green), Blend(a.Blue, b.Blue, c.Blue, d.Blue));
    }

    public static bool Matches(TextureIslandColour island, SKColor representative, int colourTolerance, int variationTolerance)
    {
        var centre = island.Centre;
        var matchingCentre = Difference(centre, representative) <= colourTolerance;
        var maximumError = colourTolerance + (variationTolerance + 1) / 2;
        var matchingExtremes = Difference(island.Minimum, representative) <= maximumError
            && Difference(island.Maximum, representative) <= maximumError;
        return matchingCentre && matchingExtremes;
    }

    private static int Difference(SKColor a, SKColor b) => Math.Max(Math.Abs(a.Red - b.Red),
        Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)));
}
