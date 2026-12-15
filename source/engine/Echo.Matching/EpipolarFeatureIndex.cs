using Echo.Models;

namespace Echo.Matching;

/// <summary>Conservative spatial filter for the CPU guided search. One index per right photograph in a pair.</summary>
internal sealed class EpipolarFeatureIndex
{
    private readonly int[] heads;
    private readonly int[] next;
    private readonly double[] minX;
    private readonly double[] maxX;
    private readonly double[] minY;
    private readonly double[] maxY;
    private readonly int side;

    public EpipolarFeatureIndex(List<Feature> features)
    {
        side = Math.Clamp((int)Math.Sqrt(features.Count / 8.0), 1, 64);
        heads = new int[side * side];
        Array.Fill(heads, -1);
        next = new int[features.Count];
        minX = new double[side];
        maxX = new double[side];
        minY = new double[side];
        maxY = new double[side];
        Array.Fill(minX, double.PositiveInfinity);
        Array.Fill(minY, double.PositiveInfinity);
        Array.Fill(maxX, double.NegativeInfinity);
        Array.Fill(maxY, double.NegativeInfinity);

        double width = 1;
        double height = 1;
        foreach (var feature in features)
        {
            width = Math.Max(width, feature.X);
            height = Math.Max(height, feature.Y);
        }

        for (var i = features.Count - 1; i >= 0; i--)
        {
            var feature = features[i];
            var x = Math.Clamp((int)(feature.X / width * side), 0, side - 1);
            var y = Math.Clamp((int)(feature.Y / height * side), 0, side - 1);
            minX[x] = Math.Min(minX[x], feature.X);
            maxX[x] = Math.Max(maxX[x], feature.X);
            minY[y] = Math.Min(minY[y], feature.Y);
            maxY[y] = Math.Max(maxY[y], feature.Y);
            var cell = y * side + x;
            next[i] = heads[cell];
            heads[cell] = i;
        }
    }

    public int Candidates(double a, double b, double c, double limit, Span<int> output)
    {
        // Use actual extrema and the same evaluation order as the point predicate.
        // Rounding grid boundaries or dividing by a near-zero coefficient can lose edge hits.
        var lowerX = a < 0 ? maxX : minX;
        var upperX = a < 0 ? minX : maxX;
        var lowerY = b < 0 ? maxY : minY;
        var upperY = b < 0 ? minY : maxY;
        var count = 0;
        for (var y = 0; y < side; y++)
        {
            var low = b * lowerY[y];
            var high = b * upperY[y];
            for (var x = 0; x < side; x++)
            {
                if (a * lowerX[x] + low + c > limit || a * upperX[x] + high + c < -limit)
                {
                    continue;
                }

                for (var i = heads[y * side + x]; i >= 0; i = next[i])
                {
                    output[count++] = i;
                }
            }
        }

        return count;
    }
}
