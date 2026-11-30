namespace Echo.Texturing.Layout;

internal static class TextureGapVacancies
{
    public static List<TextureGapRegion> Collect(TextureAtlasOccupancy atlas, TextureGapRegion bounds, CancellationToken cancellation)
    {
        var vacancies = new List<TextureGapRegion>();
        var pending = new Stack<TextureGapRegion>();
        pending.Push(bounds);
        while (pending.TryPop(out var region))
        {
            cancellation.ThrowIfCancellationRequested();
            if (atlas.IsEmpty(region))
            {
                vacancies.Add(region);
                continue;
            }

            var terminal = region.Width == 1 && region.Height == 1;
            if (terminal || atlas.IsFull(region))
            {
                continue;
            }

            if (region.Width >= region.Height)
            {
                var half = region.Width / 2;
                pending.Push(region with
                {
                    X = region.X + half,
                    Width = region.Width - half
                });
                pending.Push(region with
                {
                    Width = half
                });
            }
            else
            {
                var half = region.Height / 2;
                pending.Push(region with
                {
                    Y = region.Y + half,
                    Height = region.Height - half
                });
                pending.Push(region with
                {
                    Height = half
                });
            }
        }

        for (var pass = 0; pass < 8; pass++)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = vacancies.Count;
            vacancies = Coalesce(Coalesce(vacancies, true), false);
            if (vacancies.Count == count)
            {
                break;
            }
        }

        return vacancies;
    }

    private static List<TextureGapRegion> Coalesce(List<TextureGapRegion> regions, bool horizontal)
    {
        var ordered = horizontal
            ? regions.OrderBy(region => region.Y).ThenBy(region => region.Height).ThenBy(region => region.X)
            : regions.OrderBy(region => region.X).ThenBy(region => region.Width).ThenBy(region => region.Y);
        var result = new List<TextureGapRegion>(regions.Count);
        foreach (var region in ordered)
        {
            if (result.Count > 0)
            {
                var previous = result[^1];
                var sameBand = horizontal
                    ? previous.Y == region.Y && previous.Height == region.Height
                    : previous.X == region.X && previous.Width == region.Width;
                var adjacent = horizontal ? previous.X + previous.Width == region.X : previous.Y + previous.Height == region.Y;
                if (sameBand && adjacent)
                {
                    result[^1] = horizontal
                        ? previous with
                        {
                            Width = previous.Width + region.Width
                        }
                        : previous with
                        {
                            Height = previous.Height + region.Height
                        };
                    continue;
                }
            }

            result.Add(region);
        }

        return result;
    }
}
