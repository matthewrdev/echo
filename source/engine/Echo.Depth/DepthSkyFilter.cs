using Echo.Models;

namespace Echo.Depth;

public static class DepthSkyFilter
{
    public static int Apply(DepthMap map, SemanticMap semantics, CancellationToken cancellation)
    {
        var cells = ClassifyCells(semantics, map.ImageId, cancellation);
        var removed = 0;
        for (var y = 0; y < map.Height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sy = CellCoordinate(y, map.Height, semantics.Height);
            for (var x = 0; x < map.Width; x++)
            {
                var index = y * map.Width + x;
                var sx = CellCoordinate(x, map.Width, semantics.Width);
                if (map.Depth[index] <= 0 || !cells[sy * semantics.Width + sx])
                {
                    continue;
                }

                map.Depth[index] = 0;
                map.Confidence[index] = 0;
                removed++;
            }
        }

        return removed;
    }

    // Only final-level search may use this mask. Coarse estimates still supply
    // priors and neighbour selection. Keep a one-pixel guard around every
    // surviving pixel: both depth filters read a frozen 3x3 raw neighbourhood.
    public static bool[] CreateSearchMask(SemanticMap semantics, string imageId, int width, int height, CancellationToken cancellation)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var cells = ClassifyCells(semantics, imageId, cancellation);
        var mask = new bool[checked(width * height)];
        var columns = new int[width];
        for (var x = 0; x < width; x++)
        {
            columns[x] = CellCoordinate(x, width, semantics.Width);
        }

        Span<int> rows = stackalloc int[3];
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var dy = -1; dy <= 1; dy++)
            {
                rows[dy + 1] = CellCoordinate(Math.Clamp(y + dy, 0, height - 1), height, semantics.Height) * semantics.Width;
            }

            for (var x = 0; x < width; x++)
            {
                var sky = true;
                for (var dy = -1; dy <= 1 && sky; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var sx = columns[Math.Clamp(x + dx, 0, width - 1)];
                        if (!cells[rows[dy + 1] + sx])
                        {
                            sky = false;
                            break;
                        }
                    }
                }

                mask[y * width + x] = sky;
            }
        }

        return mask;
    }

    private static bool[] ClassifyCells(SemanticMap semantics, string imageId, CancellationToken cancellation)
    {
        var valid = semantics.ImageId == imageId && semantics.Width > 0 && semantics.Height > 0
            && (long)semantics.Width * semantics.Height == semantics.SkySamples.Count;
        if (!valid)
        {
            throw new ArgumentException("Sky filtering requires matching sky probabilities.", nameof(semantics));
        }
        // Classify each low-resolution semantic cell once. Paged probability
        // buffers must not be reread four times for every full-resolution pixel.
        var cells = new bool[semantics.SkySamples.Count];
        for (var y = 0; y < semantics.Height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < semantics.Width; x++)
            {
                cells[y * semantics.Width + x] = IsSkyCell(semantics, x, y);
            }
        }

        return cells;
    }

    private static int CellCoordinate(int pixel, int pixels, int cells) =>
        Math.Clamp((int)Math.Floor((pixel + .5) / pixels * cells - .5), 0, cells - 1);

    public static bool IsSky(SemanticMap map, double u, double v)
    {
        if (map.SkySamples.Count == 0)
        {
            return false;
        }
        // Require all four neighbouring labels to agree. Clamp at the image
        // border so the topmost sky pixels are masked as well as the interior.
        var x = Math.Clamp((int)Math.Floor(u * map.Width - .5), 0, map.Width - 1);
        var y = Math.Clamp((int)Math.Floor(v * map.Height - .5), 0, map.Height - 1);
        return IsSkyCell(map, x, y);
    }

    private static bool IsSkyCell(SemanticMap map, int x, int y)
    {
        var nextX = Math.Min(x + 1, map.Width - 1);
        var nextY = Math.Min(y + 1, map.Height - 1);
        var minimum = Math.Min(Math.Min(map.SkySamples[y * map.Width + x], map.SkySamples[y * map.Width + nextX]),
            Math.Min(map.SkySamples[nextY * map.Width + x], map.SkySamples[nextY * map.Width + nextX]));
        return minimum >= 204;
    }
}
