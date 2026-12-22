using Echo.Models;
using SkiaSharp;

namespace Echo.SceneSemantics;

internal static class SkyMaskRefinement
{
    public static void Apply(SemanticMap map, float[] logits, ReadOnlySpan<SKColor> samples, bool swapRedBlue,
        SkyElevation horizon, CancellationToken cancellation)
    {
        var width = map.Width;
        var height = map.Height;
        var probabilities = Resample(logits, width, height, cancellation);
        var colours = new SKColor[probabilities.Length];
        var spread = new byte[colours.Length];
        SampleColours(width, height, samples, colours, spread, cancellation);
        var palette = new PhotoSkyColours(colours, probabilities, spread, cancellation);
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                var prediction = probabilities[i];
                var local = prediction is > .008f and < .999f
                    ? Filter(x, y, width, height, colours, probabilities) : prediction;
                var refined = palette.Refine(colours[i], local, prediction);
                // Keep textured foreground along a mixed cell unless all four samples look like sky.
                if (spread[i] > 4 && refined is > .64f and < .99f)
                {
                    var first = y * 4 * width + 2 * x;
                    var plausible = palette.HasSky && spread[i] <= 12;
                    var uniformSky = plausible && MatchesBlock(palette, samples, first, 2 * width);
                    if (!uniformSky)
                    {
                        refined = .6f;
                    }
                }

                // Map the calibrated decision boundary to Echo's shared 80% sky threshold.
                const float midpoint = .65f;
                var score = refined < midpoint ? refined * .8f / midpoint : 1f - (1f - refined) * .2f / (1f - midpoint);
                map.Sky[i] = (byte)MathF.Round(255 * score);
            }
        }

        if (!palette.HasSky)
        {
            BrightSkyOpening.Recover(width, height, colours, spread, probabilities, map.Sky, cancellation);
            BlueSkyOpening.Recover(width, height, colours, spread, probabilities, map.Sky, swapRedBlue, horizon, cancellation);
        }
    }

    private static bool MatchesBlock(PhotoSkyColours palette, ReadOnlySpan<SKColor> samples, int start, int stride)
    {
        var top = palette.MatchesSky(samples[start]) && palette.MatchesSky(samples[start + 1]);
        if (!top)
        {
            return false;
        }

        return palette.MatchesSky(samples[start + stride]) && palette.MatchesSky(samples[start + stride + 1]);
    }

    private static float[] Resample(float[] logits, int width, int height, CancellationToken cancellation)
    {
        const int side = SkySegmentationSession.Side;
        for (var i = 0; i < logits.Length; i++)
        {
            logits[i] = 1f / (1f + MathF.Exp(-logits[i]));
        }

        var result = new float[checked(width * height)];
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var v = Math.Clamp((y + .5f) * side / height - .5f, 0, side - 1);
            var row = (int)v * side;
            var next = Math.Min(row + side, (side - 1) * side);
            var dy = v - (int)v;
            for (var x = 0; x < width; x++)
            {
                var u = Math.Clamp((x + .5f) * side / width - .5f, 0, side - 1);
                var left = (int)u;
                var right = Math.Min(left + 1, side - 1);
                var dx = u - left;
                var top = logits[row + left] * (1 - dx) + logits[row + right] * dx;
                var bottom = logits[next + left] * (1 - dx) + logits[next + right] * dx;
                result[y * width + x] = top * (1 - dy) + bottom * dy;
            }
        }

        return result;
    }

    private static void SampleColours(int width, int height, ReadOnlySpan<SKColor> grid, SKColor[] colours,
        byte[] spread, CancellationToken cancellation)
    {
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var offset = y * 4 * width + 2 * x;
                var a = grid[offset];
                var b = grid[offset + 1];
                var c = grid[offset + 2 * width];
                var d = grid[offset + 2 * width + 1];
                colours[y * width + x] = new SKColor((byte)((a.Red + b.Red + c.Red + d.Red) / 4),
                    (byte)((a.Green + b.Green + c.Green + d.Green) / 4), (byte)((a.Blue + b.Blue + c.Blue + d.Blue) / 4));
                var low = Math.Min(Math.Min(a.Green, b.Green), Math.Min(c.Green, d.Green));
                var high = Math.Max(Math.Max(a.Green, b.Green), Math.Max(c.Green, d.Green));
                spread[y * width + x] = (byte)(high - low);
            }
        }
    }

    private static float Filter(int x, int y, int width, int height, SKColor[] colours, float[] probabilities)
    {
        const int radius = 7;
        const float colourSigma = 8;
        const float spatialSigma = 4;
        var centre = colours[y * width + x];
        var sum = 0f;
        var weights = 0f;
        for (var v = Math.Max(0, y - radius); v <= Math.Min(height - 1, y + radius); v++)
        {
            for (var u = Math.Max(0, x - radius); u <= Math.Min(width - 1, x + radius); u++)
            {
                var i = v * width + u;
                var sample = colours[i];
                var r = sample.Red - centre.Red;
                var g = sample.Green - centre.Green;
                var b = sample.Blue - centre.Blue;
                var distance = (r * r + g * g + b * b) / (6 * colourSigma * colourSigma)
                    + ((x - u) * (x - u) + (y - v) * (y - v)) / (2 * spatialSigma * spatialSigma);
                if (distance > 7)
                {
                    continue;
                }

                var weight = MathF.Exp(-distance);
                sum += weight * probabilities[i];
                weights += weight;
            }
        }

        return sum / weights;
    }
}
