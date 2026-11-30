namespace Echo.Texturing.Layout;

public static class TextureMaskSearch
{
    public static TextureMaskPlacement? Find(TextureAtlasOccupancy atlas, IReadOnlyList<TextureMask> masks,
        int maximumBottom, CancellationToken cancellation, int minimumBottom = 1)
        => FindCore(atlas, masks, maximumBottom, cancellation, minimumBottom, null);

    internal static TextureMaskPlacement? FindBudgeted(TextureAtlasOccupancy atlas, IReadOnlyList<TextureMask> masks,
        int maximumBottom, CancellationToken cancellation, TexturePackingBudget budget)
        => FindCore(atlas, masks, maximumBottom, cancellation, 1, budget);

    private static TextureMaskPlacement? FindCore(TextureAtlasOccupancy atlas, IReadOnlyList<TextureMask> masks,
        int maximumBottom, CancellationToken cancellation, int minimumBottom, TexturePackingBudget? budget)
    {
        TextureMaskPlacement? best = null;
        var bestBottom = Math.Min(atlas.Size, maximumBottom) + 1;
        foreach (var mask in masks)
        {
            for (var y = Math.Max(0, minimumBottom - mask.Height); y + mask.Height < bestBottom; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var x = 0; x + mask.Width <= atlas.Size;)
                {
                    if (budget != null && !budget.TrySpend(1))
                    {
                        return best;
                    }

                    var next = atlas.NextX(mask, x, y);
                    if (next == x)
                    {
                        best = new TextureMaskPlacement(x, y, mask.QuarterTurns);
                        bestBottom = y + mask.Height;
                        break;
                    }

                    x = next;
                }
            }
        }

        return best;
    }
}
