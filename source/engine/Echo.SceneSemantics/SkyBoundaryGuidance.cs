using SkiaSharp;

namespace Echo.SceneSemantics;

/// <summary>Refine the context prediction using local colour similarity in the rectified photograph.</summary>
internal static class SkyBoundaryGuidance
{
    public static float[] Apply(SemanticProbabilityPlanes context, ReadOnlySpan<SKColor> pixels,
        int cellSize, CancellationToken cancellation)
    {
        var width = context.Width;
        var height = context.Height;
        var colours = AverageColours(width, height, pixels, cellSize, cancellation);
        var guided = new float[context.Sky.Length];
        var priority = new float[guided.Length];
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                var original = context.Sky[index];
                var refined = original is > .01f and < .99f ? Filter(context, colours, x, y) : original;
                guided[index] = refined;
                var uncertain = original is > SemanticTileConstants.ConfidentNegative and < SemanticTileConstants.ConfidentPositive;
                // Keep the model involved where the image edge and context disagree.
                priority[index] = (uncertain ? 1f : 0f) + 6f * MathF.Abs(original - refined);
            }
        }

        // Every neighbourhood reads the same unmodified context, including at tile borders.
        guided.CopyTo(context.Sky, 0);
        return priority;
    }

    private static SKColor[] AverageColours(int width, int height, ReadOnlySpan<SKColor> pixels,
        int cellSize, CancellationToken cancellation)
    {
        var stride = width * cellSize;
        var area = cellSize * cellSize;
        var colours = new SKColor[width * height];
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var red = 0;
                var green = 0;
                var blue = 0;
                for (var row = 0; row < cellSize; row++)
                {
                    var start = (y * cellSize + row) * stride + x * cellSize;
                    foreach (var colour in pixels.Slice(start, cellSize))
                    {
                        red += colour.Red;
                        green += colour.Green;
                        blue += colour.Blue;
                    }
                }

                // The range kernel is invariant to swapping red and blue.
                colours[y * width + x] = new SKColor((byte)(red / area), (byte)(green / area), (byte)(blue / area));
            }
        }

        return colours;
    }

    private static float Filter(SemanticProbabilityPlanes context, SKColor[] colours, int x, int y)
    {
        const int radius = 5;
        const float spatialScale = 1f / (2 * 3.25f * 3.25f);
        const float colourScale = 1f / (2 * 3 * 16 * 16);
        var centre = colours[y * context.Width + x];
        var total = 0f;
        var sum = 0f;
        for (var dy = -radius; dy <= radius; dy++)
        {
            var row = Math.Clamp(y + dy, 0, context.Height - 1) * context.Width;
            for (var dx = -radius; dx <= radius; dx++)
            {
                var index = row + Math.Clamp(x + dx, 0, context.Width - 1);
                var sample = colours[index];
                var r = sample.Red - centre.Red;
                var g = sample.Green - centre.Green;
                var b = sample.Blue - centre.Blue;
                var weight = MathF.Exp(-(dx * dx + dy * dy) * spatialScale - (r * r + g * g + b * b) * colourScale);
                sum += context.Sky[index] * weight;
                total += weight;
            }
        }

        return sum / total;
    }
}
