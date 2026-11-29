using Echo.Geometry;

namespace Echo.Texturing.Rasterization;

public sealed class LensFlareField
{
    private const int GridSize = 8;
    private readonly List<V3>[] observations = Enumerable.Range(0, GridSize * GridSize).Select(_ => new List<V3>()).ToArray();
    private readonly V3[] corrections = new V3[GridSize * GridSize];

    public bool HasCorrection => corrections.Any(value => value.X > 0);

    public void Observe(double x, double y, V3 difference)
    {
        var column = Math.Clamp((int)(x * GridSize), 0, GridSize - 1);
        var row = Math.Clamp((int)(y * GridSize), 0, GridSize - 1);
        observations[row * GridSize + column].Add(difference);
    }

    public void Solve()
    {
        for (var index = 0; index < observations.Length; index++)
        {
            var samples = observations[index];
            var positive = samples.Where(sample => sample.X > 0).ToArray();
            // Require repeated, consistent evidence. Zero observations vote against correction.
            if (positive.Length < 6 || positive.Length < samples.Count * .65)
            {
                continue;
            }

            var median = new V3(Median(positive.Select(value => value.X)), Median(positive.Select(value => value.Y)), Median(positive.Select(value => value.Z)));
            var residual = Median(positive.Select(value => (value - median).Length));
            if (residual <= 12)
            {
                corrections[index] = median * .8;
            }
        }
    }

    public V3 At(double x, double y)
    {
        var gx = Math.Clamp(x * GridSize - .5, 0, GridSize - 1);
        var gy = Math.Clamp(y * GridSize - .5, 0, GridSize - 1);
        var column = (int)gx;
        var row = (int)gy;
        var right = Math.Min(column + 1, GridSize - 1);
        var bottom = Math.Min(row + 1, GridSize - 1);
        var dx = gx - column;
        var dy = gy - row;
        return corrections[row * GridSize + column] * ((1 - dx) * (1 - dy))
            + corrections[row * GridSize + right] * (dx * (1 - dy))
            + corrections[bottom * GridSize + column] * ((1 - dx) * dy)
            + corrections[bottom * GridSize + right] * (dx * dy);
    }

    private double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }
}
