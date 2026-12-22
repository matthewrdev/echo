using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Texturing.Adaptive;

// The global packing scale is fixed. Spend only space still free around a
// photographed chart, without moving its neighbours or reducing their scale.
internal static class ChartExpansion
{
    public static int Expand(IReadOnlyList<TexturePatch> patches, int size, int gutter,
        double scale, CancellationToken cancellation)
    {
        var atlas = new TextureAtlasOccupancy(size);
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            var mask = TextureMaskBuilder.Build(patch, scale, 1, gutter, patch.QuarterTurns, cancellation);
            var x = (int)patch.AtlasBounds.Left - gutter;
            var y = (int)patch.AtlasBounds.Top - gutter;
            // Profile packing can succeed where the more conservative
            // pixel masks disagree. Keep that layout completely intact.
            if (!atlas.CanPlace(mask, x, y))
            {
                return 0;
            }

            atlas.Place(mask, x, y);
        }

        var expanded = 0;
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            if (patch.Inferred == true || patch.DetailScale is not > 1)
            {
                continue;
            }

            var x = (int)patch.AtlasBounds.Left - gutter;
            var y = (int)patch.AtlasBounds.Top - gutter;
            var original = TextureMaskBuilder.Build(patch, scale, 1, gutter, patch.QuarterTurns, cancellation);
            atlas.RemoveDisjoint(original, x, y);
            if (TryExpand(atlas, patch, original, scale, gutter, cancellation))
            {
                expanded++;
            }
            else
            {
                atlas.Place(original, x, y);
            }
        }

        return expanded;
    }

    private static bool TryExpand(TextureAtlasOccupancy atlas, TexturePatch patch, TextureMask original,
        double scale, int gutter, CancellationToken cancellation)
    {
        var x = (int)patch.AtlasBounds.Left - gutter;
        var y = (int)patch.AtlasBounds.Top - gutter;
        var extent = Math.Max(original.Width, original.Height) - 2 * gutter;
        // Limit the local search to a few packing pixels on each side.
        var growth = Math.Min(.5, 16d / extent);
        for (var step = 0; step < 4 && growth * extent >= 1; step++)
        {
            var factor = 1 + growth;
            growth *= .5;
            var mask = TextureMaskBuilder.Build(patch, scale * factor, 1, gutter, patch.QuarterTurns, cancellation);
            var placement = Find(atlas, mask, original, x, y);
            if (placement == null)
            {
                continue;
            }

            // Scaling float bounds can change a rasterised edge by one cell.
            // Check the exact final coordinates before modifying the layout.
            var candidate = new TexturePatch { Bounds = patch.Bounds };
            candidate.Triangles.AddRange(patch.Triangles);
            foreach (var entry in patch.Coordinates)
            {
                candidate.Coordinates.Add(entry.Key, [entry.Value[0], entry.Value[1]]);
            }

            TextureCompletionBudget.Scale(candidate, factor);
            var final = TextureMaskBuilder.Build(candidate, scale, 1, gutter, patch.QuarterTurns, cancellation);
            if (!atlas.CanPlace(final, placement.X, placement.Y))
            {
                continue;
            }

            atlas.Place(final, placement.X, placement.Y);
            TextureCompletionBudget.Scale(patch, factor);
            var rotated = patch.QuarterTurns % 2 != 0;
            var width = rotated ? patch.Bounds.Height : patch.Bounds.Width;
            var height = rotated ? patch.Bounds.Width : patch.Bounds.Height;
            var left = placement.X + gutter;
            var top = placement.Y + gutter;
            patch.AtlasBounds = new SKRect(left, top, (float)(left + width * scale), (float)(top + height * scale));
            return true;
        }

        return false;
    }

    private static TextureMaskPlacement? Find(TextureAtlasOccupancy atlas, TextureMask mask,
        TextureMask original, int x, int y)
    {
        var left = Math.Max(0, x + original.Width - mask.Width);
        var top = Math.Max(0, y + original.Height - mask.Height);
        var right = Math.Min(x, atlas.Size - mask.Width);
        var bottom = Math.Min(y, atlas.Size - mask.Height);
        for (var row = top; row <= bottom; row++)
        {
            var column = left;
            while (column <= right)
            {
                var next = atlas.NextX(mask, column, row);
                if (next == column)
                {
                    return new TextureMaskPlacement(column, row, mask.QuarterTurns);
                }

                column = next;
            }
        }

        return null;
    }
}
