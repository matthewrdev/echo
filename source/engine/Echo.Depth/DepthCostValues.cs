namespace Echo.Depth;

// Float costs are promoted on access, before any arithmetic. This keeps the
// original double selection/interpolation contract without copying each plane.
internal readonly ref struct DepthCostValues
{
    private readonly ReadOnlySpan<double> doubles;
    private readonly ReadOnlySpan<float> singles;

    public DepthCostValues(ReadOnlySpan<double> values)
    {
        doubles = values;
        singles = default;
    }

    public DepthCostValues(ReadOnlySpan<float> values)
    {
        singles = values;
        doubles = default;
    }

    public int Length => singles.IsEmpty ? doubles.Length : singles.Length;
    public double this[int index] => singles.IsEmpty ? doubles[index] : singles[index];
}
