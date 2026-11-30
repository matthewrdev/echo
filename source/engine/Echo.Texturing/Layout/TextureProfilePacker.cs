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
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            // Sub-texel rounding and coarse placement cost more than the image
            // itself for tiny charts. Keep their silhouette and placement precise.
            var cellSize = Math.Max(patch.Bounds.Width, patch.Bounds.Height) * scale <= 16 ? 1 : 2;
            var stride = cellSize == 1 ? 1 : 4;
            var padding = (int)Math.Ceiling((double)gutter / cellSize) * cellSize;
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

                for (var x = 0; x + profile.Width * cellSize <= size; x += stride)
                {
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

            if (best == null)
            {
                return false;
            }

            for (var offset = 0; offset < best.Width; offset++)
            {
                if (best.Bottom[offset] >= 0)
                {
                    for (var cell = 0; cell < cellSize; cell++)
                    {
                        var column = bestX + offset * cellSize + cell;
                        skyline[column] = Math.Max(skyline[column], bestY + best.Bottom[offset] * cellSize);
                    }
                }
            }

            patch.QuarterTurns = best.QuarterTurns;
            var rotated = best.QuarterTurns % 2 != 0;
            patch.AtlasBounds = new SKRect(bestX + padding, bestY + padding,
                (float)(bestX + padding + (rotated ? patch.Bounds.Height : patch.Bounds.Width) * scale),
                (float)(bestY + padding + (rotated ? patch.Bounds.Width : patch.Bounds.Height) * scale));
        }

        return true;
    }
}
