using Echo.Models;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

internal static class TexturePatternMatcher
{
    public static IReadOnlyList<TextureReuseGroup> Group(IReadOnlyList<TexturePatternCandidate> islands, Settings settings,
        CancellationToken cancellation)
    {
        var groups = new List<TextureReuseGroup>();
        var buckets = new Dictionary<int, List<TextureReuseGroup>>();
        var tolerance = settings.TextureReuseColourTolerance;
        var step = Math.Max(1, tolerance);
        foreach (var island in islands.OrderByDescending(item => Math.Max(item.Pattern.ExtentX, item.Pattern.ExtentY)))
        {
            cancellation.ThrowIfCancellationRequested();
            var mean = island.Pattern.Mean;
            TextureReuseGroup? match = null;
            var rotation = 0;
            for (var r = Math.Max(0, mean.Red / step - 1); r <= mean.Red / step + 1 && match == null; r++)
            {
                for (var g = Math.Max(0, mean.Green / step - 1); g <= mean.Green / step + 1 && match == null; g++)
                {
                    for (var b = Math.Max(0, mean.Blue / step - 1); b <= mean.Blue / step + 1 && match == null; b++)
                    {
                        if (!buckets.TryGetValue((r << 16) | (g << 8) | b, out var candidates))
                        {
                            continue;
                        }

                        foreach (var candidate in candidates)
                        {
                            var closeMean = Difference(mean, candidate.Colour) <= tolerance;
                            if (!closeMean)
                            {
                                continue;
                            }

                            for (var turn = 0; turn < 4; turn++)
                            {
                                if (Matches(island.Pattern, candidate.Pattern!, turn, settings.TextureReuseVariationTolerance, cancellation))
                                {
                                    match = candidate;
                                    rotation = turn;
                                    break;
                                }
                            }

                            if (match != null)
                            {
                                break;
                            }
                        }
                    }
                }
            }

            if (match == null)
            {
                match = new TextureReuseGroup(island.Pattern);
                groups.Add(match);
                var key = ((mean.Red / step) << 16) | ((mean.Green / step) << 8) | (mean.Blue / step);
                if (!buckets.TryGetValue(key, out var bucket))
                {
                    bucket = [];
                    buckets.Add(key, bucket);
                }

                bucket.Add(match);
            }

            match.Islands.Add(island.Island);
            match.Rotations.Add(island.Island, rotation);
        }

        return groups.Where(group => group.Islands.Count > 1).ToArray();
    }

    private static bool Matches(TextureIslandPattern island, TextureIslandPattern representative, int rotation,
        int tolerance, CancellationToken cancellation)
    {
        if (!Compare(island, representative, rotation, tolerance, 4, cancellation))
        {
            return false;
        }

        var extent = Math.Max(Math.Max(island.ExtentX, island.ExtentY), Math.Max(representative.ExtentX, representative.ExtentY));
        return Compare(island, representative, rotation, tolerance, Math.Max(4, (int)Math.Ceiling(extent * 2)), cancellation);
    }

    private static bool Compare(TextureIslandPattern island, TextureIslandPattern representative, int rotation,
        int tolerance, int steps, CancellationToken cancellation)
    {
        double squaredError = 0;
        var maximumSquaredError = (double)tolerance * tolerance * 3 * (steps + 1) * (steps + 1);
        for (var y = 0; y <= steps; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x <= steps; x++)
            {
                var u = (double)x / steps;
                var v = (double)y / steps;
                var rotated = TexturePatternTransform.Rotate(u, v, rotation);
                var a = island.Sample(u, v);
                var b = representative.Sample(rotated.X, rotated.Y);
                if (Difference(a, b) > tolerance * 3)
                {
                    return false;
                }

                squaredError += Square(a.Red - b.Red) + Square(a.Green - b.Green) + Square(a.Blue - b.Blue);
                if (squaredError > maximumSquaredError)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static int Difference(SKColor a, SKColor b) => Math.Max(Math.Abs(a.Red - b.Red),
        Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)));

    private static int Square(int value) => value * value;
}
