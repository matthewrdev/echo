using System.Numerics;

namespace Echo.Texturing.Layout;

// A run-local index of empty rectangles inside the padded island silhouettes.
// Small charts spend their search budget on actual holes, not occupied pixels.
internal sealed class TextureGapSpaces
{
    private readonly List<TextureGapRegion>[] bins;
    private readonly int levels;

    public TextureGapSpaces(TextureAtlasOccupancy atlas, CancellationToken cancellation)
    {
        levels = BitOperations.Log2((uint)atlas.Size) + 1;
        bins = Enumerable.Range(0, levels * levels).Select(_ => new List<TextureGapRegion>()).ToArray();
        var vacancies = TextureGapVacancies.Collect(atlas,
            new TextureGapRegion(0, 0, atlas.Size, atlas.Size), cancellation);
        foreach (var vacancy in vacancies)
        {
            Add(vacancy);
        }
    }

    public TextureMaskPlacement? Take(IReadOnlyList<TextureMask> masks, TexturePackingBudget budget,
        CancellationToken cancellation)
    {
        List<TextureGapRegion>? selected = null;
        var selectedIndex = -1;
        var rotation = 0;
        var bestArea = long.MaxValue;
        foreach (var mask in masks)
        {
            var firstWidth = BitOperations.Log2((uint)Math.Max(1, mask.Width));
            var firstHeight = BitOperations.Log2((uint)Math.Max(1, mask.Height));
            for (var width = firstWidth; width < levels; width++)
            {
                for (var height = firstHeight; height < levels; height++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if ((1L << (width + height)) >= bestArea)
                    {
                        continue;
                    }

                    var bin = bins[width * levels + height];
                    // Bins bound both dimensions. A short deterministic tail probe
                    // avoids rescanning thousands of equivalent holes for every chart.
                    for (var index = bin.Count - 1; index >= Math.Max(0, bin.Count - 64); index--)
                    {
                        if (!budget.TrySpend(1))
                        {
                            return null;
                        }

                        var region = bin[index];
                        var fits = region.Width >= mask.Width && region.Height >= mask.Height;
                        if (fits && region.Area < bestArea)
                        {
                            selected = bin;
                            selectedIndex = index;
                            rotation = mask.QuarterTurns;
                            bestArea = region.Area;
                        }
                    }
                }
            }
        }

        if (selected == null)
        {
            return null;
        }

        var space = selected[selectedIndex];
        selected[selectedIndex] = selected[^1];
        selected.RemoveAt(selected.Count - 1);
        var chosen = masks[rotation];
        var remainingWidth = space.Width - chosen.Width;
        var remainingHeight = space.Height - chosen.Height;
        if (remainingWidth > remainingHeight)
        {
            Add(new TextureGapRegion(space.X + chosen.Width, space.Y, remainingWidth, space.Height));
            Add(new TextureGapRegion(space.X, space.Y + chosen.Height, chosen.Width, remainingHeight));
        }
        else
        {
            Add(new TextureGapRegion(space.X + chosen.Width, space.Y, remainingWidth, chosen.Height));
            Add(new TextureGapRegion(space.X, space.Y + chosen.Height, space.Width, remainingHeight));
        }

        return new TextureMaskPlacement(space.X, space.Y, rotation);
    }

    public TextureMaskPlacement? FindShape(TextureAtlasOccupancy atlas, IReadOnlyList<TextureMask> masks,
        TexturePackingBudget budget, CancellationToken cancellation)
    {
        foreach (var mask in masks)
        {
            if (mask.Spans.Length == 0)
            {
                continue;
            }

            // The widest occupied run anchors the shape to actual free regions.
            // Other rows may cross rectangle boundaries, subject to the complete
            // padded silhouette collision check below.
            var anchor = mask.Spans[0];
            var firstWidth = BitOperations.Log2((uint)(anchor.End - anchor.Start));
            for (var width = firstWidth; width < levels; width++)
            {
                for (var height = 0; height < levels; height++)
                {
                    var bin = bins[width * levels + height];
                    for (var index = bin.Count - 1; index >= Math.Max(0, bin.Count - 64); index--)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var region = bin[index];
                        if (region.Width < anchor.End - anchor.Start)
                        {
                            continue;
                        }

                        for (var vertical = 0; vertical < 3; vertical++)
                        {
                            var y = region.Y + (region.Height - 1) * vertical / 2 - anchor.Y;
                            for (var horizontal = 0; horizontal < 3; horizontal++)
                            {
                                if (!budget.TrySpend(1))
                                {
                                    return null;
                                }

                                var x = region.X - anchor.Start
                                    + (region.Width - (anchor.End - anchor.Start)) * horizontal / 2;
                                if (atlas.CanPlace(mask, x, y))
                                {
                                    return new TextureMaskPlacement(x, y, mask.QuarterTurns);
                                }
                            }
                        }
                    }
                }
            }
        }

        return null;
    }

    public void Reclaim(TextureAtlasOccupancy atlas, TextureMask mask, TextureMaskPlacement placement,
        bool rectangularFit, CancellationToken cancellation)
    {
        var bounds = new TextureGapRegion(placement.X, placement.Y, mask.Width, mask.Height);
        if (rectangularFit)
        {
            // Take reserved this bounding box. Return all its unoccupied corners
            // and internal holes rather than charging them to the island.
            foreach (var region in TextureGapVacancies.Collect(atlas, bounds, cancellation))
            {
                Add(region);
            }

            return;
        }

        // A silhouette fit can straddle several indexed rectangles. Refresh every
        // intersected region against the updated occupancy before another search.
        var vacancies = new List<TextureGapRegion>();
        foreach (var bin in bins)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var index = bin.Count - 1; index >= 0; index--)
            {
                var region = bin[index];
                var outside = region.X >= bounds.X + bounds.Width || bounds.X >= region.X + region.Width
                    || region.Y >= bounds.Y + bounds.Height || bounds.Y >= region.Y + region.Height;
                if (outside || atlas.IsEmpty(region))
                {
                    continue;
                }

                bin[index] = bin[^1];
                bin.RemoveAt(bin.Count - 1);
                vacancies.AddRange(TextureGapVacancies.Collect(atlas, region, cancellation));
            }
        }

        foreach (var vacancy in vacancies)
        {
            Add(vacancy);
        }
    }

    private void Add(TextureGapRegion region)
    {
        if (region.Width <= 0 || region.Height <= 0)
        {
            return;
        }

        var width = BitOperations.Log2((uint)region.Width);
        var height = BitOperations.Log2((uint)region.Height);
        bins[width * levels + height].Add(region);
    }

}
