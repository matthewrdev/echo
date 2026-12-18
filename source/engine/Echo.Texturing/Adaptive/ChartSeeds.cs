using System.Numerics;

namespace Echo.Texturing.Adaptive;

internal static class ChartSeeds
{
    public static int[] Select(ChartSurface surface, double[] mass, CancellationToken cancellation)
    {
        var components = surface.Components(null, cancellation);
        var seeds = new SortedSet<int>();
        for (var face = 0; face < surface.Count; face++)
        {
            if (components.Find(face) == face)
            {
                seeds.Add(face);
            }
        }

        // Start each connected component, then sample rough or expansive
        // regions more densely. Draw without replacement in batches.
        var target = Math.Max(1, (int)Math.Round(surface.Count / 1088d));
        var sampled = new HashSet<int>();
        var cumulative = new double[mass.Length];
        var state = new UInt128(0xF749A4104B9AFDA1, 0x0B03C242894AC510);
        while (sampled.Count < target)
        {
            cancellation.ThrowIfCancellationRequested();
            var sum = 0d;
            for (var face = 0; face < mass.Length; face++)
            {
                if (!sampled.Contains(face))
                {
                    sum += mass[face];
                }

                cumulative[face] = sum;
            }

            if (!(sum > 0) || !double.IsFinite(sum))
            {
                break;
            }

            var remaining = target - sampled.Count;
            for (var draw = 0; draw < remaining; draw++)
            {
                var value = Math.Min(Math.BitDecrement(sum), Next(ref state) * sum);
                var low = 0;
                var high = cumulative.Length;
                while (low < high)
                {
                    var mid = low + (high - low) / 2;
                    if (cumulative[mid] <= value)
                    {
                        low = mid + 1;
                    }
                    else
                    {
                        high = mid;
                    }
                }

                sampled.Add(low);
            }
        }

        seeds.UnionWith(sampled);
        return seeds.ToArray();
    }

    // Fixed PCG64 stream (seed 65535) keeps atlas seeds stable across runtimes.
    private static double Next(ref UInt128 state)
    {
        var multiplier = new UInt128(0x2360ED051FC65DA4, 0x4385DF649FCCF645);
        var increment = new UInt128(0x84B4FF75844DA732, 0x0449DB22E9C8E241);
        state = unchecked(state * multiplier + increment);
        var bits = BitOperations.RotateRight((ulong)(state >> 64) ^ unchecked((ulong)state), (int)(state >> 122));
        return (bits >> 11) * (1d / (1L << 53));
    }
}
