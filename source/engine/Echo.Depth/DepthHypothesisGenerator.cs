using Echo.Models;

namespace Echo.Depth;

internal static class DepthHypothesisGenerator
{
    public static int Refine(DepthMap prior, int x, int y, int width, int height,
        double near, double far, Span<double> hypotheses)
    {
        var px = x * prior.Width / width;
        var py = y * prior.Height / height;
        var count = 0;
        var minimum = float.PositiveInfinity;
        var maximum = float.NegativeInfinity;
        for (var sy = Math.Max(0, py - 1); sy <= Math.Min(prior.Height - 1, py + 1); sy++)
        {
            var row = prior.Depth.AsSpan(sy * prior.Width, prior.Width);
            for (var sx = Math.Max(0, px - 1); sx <= Math.Min(prior.Width - 1, px + 1); sx++)
            {
                var depth = row[sx];
                if (depth > 0)
                {
                    count++;
                    minimum = Math.Min(minimum, depth);
                    maximum = Math.Max(maximum, depth);
                }
            }
        }

        if (count < 2)
        {
            return 0;
        }

        var localNear = Math.Max(near, minimum * .98);
        var localFar = Math.Min(far, maximum * 1.02);
        var inverseNear = 1 / localNear;
        var inverseSpan = 1 / localFar - inverseNear;
        for (var p = 0; p < hypotheses.Length; p++)
        {
            hypotheses[p] = 1 / (inverseNear + inverseSpan * p / (hypotheses.Length - 1));
        }

        return hypotheses.Length;
    }
}
