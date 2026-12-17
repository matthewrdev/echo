using Echo.Models;

namespace Echo.Depth;

public static class DepthSkyFilter
{
    public static int Apply(DepthMap map, SemanticMap semantics, CancellationToken cancellation)
        => Apply(map, semantics, cancellation, out _);

    public static int Apply(DepthMap map, SemanticMap semantics, CancellationToken cancellation, out int validSamples)
    {
        var cells = ClassifyCells(semantics, map.ImageId, cancellation);
        var columns = CellColumns(map.Width, semantics.Width);
        validSamples = 0;
        var removed = 0;
        for (var y = 0; y < map.Height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sy = CellCoordinate(y, map.Height, semantics.Height);
            for (var x = 0; x < map.Width; x++)
            {
                var index = y * map.Width + x;
                var depth = map.Depth[index];
                if (depth <= 0)
                {
                    continue;
                }

                if (!cells[sy * semantics.Width + columns[x]])
                {
                    validSamples += float.IsFinite(depth) ? 1 : 0;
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
        var columns = CellColumns(width, semantics.Width);
        var vertical = new bool[width];
        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var top = CellCoordinate(Math.Max(0, y - 1), height, semantics.Height) * semantics.Width;
            var middle = CellCoordinate(y, height, semantics.Height) * semantics.Width;
            var bottom = CellCoordinate(Math.Min(height - 1, y + 1), height, semantics.Height) * semantics.Width;
            for (var x = 0; x < width; x++)
            {
                var sx = columns[x];
                vertical[x] = cells[top + sx] & cells[middle + sx] & cells[bottom + sx];
            }

            // Horizontal erosion of the vertical triples gives the same
            // clamped 3 by 3 guard without nine lookups per pixel.
            var row = mask.AsSpan(y * width, width);
            row[0] = vertical[0] && vertical[Math.Min(1, width - 1)];
            for (var x = 1; x < width - 1; x++)
            {
                row[x] = vertical[x - 1] & vertical[x] & vertical[x + 1];
            }

            row[^1] = vertical[^1] && vertical[Math.Max(0, width - 2)];
        }

        return mask;
    }

    private static int[] CellColumns(int width, int cells)
    {
        var columns = new int[width];
        for (var x = 0; x < width; x++)
        {
            columns[x] = CellCoordinate(x, width, cells);
        }

        return columns;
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
