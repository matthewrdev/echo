using SkiaSharp;

namespace Echo.Texturing.Layout;

public sealed class TextureProfilePacker : ITextureProfilePacker
{
    private readonly ITextureProfileBuilder profiles;

    public TextureProfilePacker(ITextureProfileBuilder profiles)
    {
        this.profiles = profiles;
    }

    public bool TryPack(IReadOnlyList<TexturePatch> patches, int size, int gutter, double scale, CancellationToken cancellation)
    {
        var skyline = new int[size];
        var heightCounts = new int[size + 1];
        heightCounts[0] = size;
        var minimumSkyline = 0;

        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            // Sub-texel rounding and coarse placement cost more than the image
            // itself for tiny charts. Keep their silhouette and placement precise.
            var cellSize = Math.Max(patch.Bounds.Width, patch.Bounds.Height) * scale <= 16 ? 1 : 2;
            var placement = FindPlacement(patch, size, gutter, scale, cellSize, skyline, minimumSkyline);
            if (placement is not TextureProfilePlacement placed)
            {
                return false;
            }

            minimumSkyline = UpdateSkyline(placed, cellSize, skyline, heightCounts, minimumSkyline, size);

            var best = placed.Profile;
            var bestX = placed.X;
            var bestY = placed.Y;
            var padding = (int)Math.Ceiling((double)gutter / cellSize) * cellSize;
            patch.QuarterTurns = best.QuarterTurns;
            var rotated = best.QuarterTurns % 2 != 0;
            patch.AtlasBounds = new SKRect(bestX + padding, bestY + padding,
                (float)(bestX + padding + (rotated ? patch.Bounds.Height : patch.Bounds.Width) * scale),
                (float)(bestY + padding + (rotated ? patch.Bounds.Width : patch.Bounds.Height) * scale));
        }

        return true;
    }

    private TextureProfilePlacement? FindPlacement(TexturePatch patch, int size, int gutter, double scale,
        int cellSize, int[] skyline, int minimumSkyline)
    {
        var stride = cellSize == 1 ? 1 : 4;
        TextureProfile? best = null;
        var bestX = 0;
        var bestY = 0;
        var bestBottom = size + 1;

        for (var rotation = 0; rotation < 4; rotation++)
        {
            var profile = profiles.Build(patch, scale, cellSize, gutter, rotation);
            if (profile.Height * cellSize > size)
            {
                continue;
            }

            // Every occupied column is at least this high. Once a placement
            // reaches that lower bound, later positions cannot improve it.
            // Keep the first position and rotation for deterministic ties.
            var maximumTop = 0;
            for (var offset = 0; offset < profile.Width; offset++)
            {
                if (profile.Bottom[offset] >= 0)
                {
                    maximumTop = Math.Max(maximumTop, profile.Top[offset]);
                }
            }

            var minimumY = Math.Max(0, minimumSkyline - maximumTop * cellSize);
            minimumY = (minimumY + cellSize - 1) / cellSize * cellSize;
            var minimumBottom = minimumY + profile.Height * cellSize;
            for (var x = 0; x + profile.Width * cellSize <= size; x += stride)
            {
                if (bestBottom <= minimumBottom)
                {
                    break;
                }

                var y = 0;
                for (var offset = 0; offset < profile.Width; offset++)
                {
                    if (profile.Bottom[offset] >= 0)
                    {
                        for (var cell = 0; cell < cellSize; cell++)
                        {
                            y = Math.Max(y, skyline[x + offset * cellSize + cell] - profile.Top[offset] * cellSize);
                        }
                    }

                    if (y + profile.Height * cellSize >= bestBottom)
                    {
                        break;
                    }
                }

                y = (y + cellSize - 1) / cellSize * cellSize;
                if (y + profile.Height * cellSize < bestBottom)
                {
                    bestBottom = y + profile.Height * cellSize;
                    best = profile;
                    bestX = x;
                    bestY = y;
                }
            }
        }

        return best == null ? null : new TextureProfilePlacement(best, bestX, bestY);
    }

    private int UpdateSkyline(TextureProfilePlacement placement, int cellSize, int[] skyline,
        int[] heightCounts, int minimumSkyline, int size)
    {
        var best = placement.Profile;
        var bestX = placement.X;
        var bestY = placement.Y;

        for (var offset = 0; offset < best.Width; offset++)
        {
            if (best.Bottom[offset] >= 0)
            {
                for (var cell = 0; cell < cellSize; cell++)
                {
                    var column = bestX + offset * cellSize + cell;
                    var previous = skyline[column];
                    var next = Math.Max(previous, bestY + best.Bottom[offset] * cellSize);
                    heightCounts[previous]--;
                    heightCounts[next]++;
                    skyline[column] = next;
                }
            }
        }

        // Skyline heights only increase. Maintain the exact lower bound
        // without scanning the entire atlas width for every small island.
        while (minimumSkyline < size && heightCounts[minimumSkyline] == 0)
        {
            minimumSkyline++;
        }

        return minimumSkyline;
    }
}
