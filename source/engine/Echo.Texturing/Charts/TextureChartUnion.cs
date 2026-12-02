namespace Echo.Texturing.Charts;

internal sealed class TextureChartUnion
{
    private readonly int[] parents;

    public TextureChartUnion(int count)
    {
        parents = Enumerable.Range(0, count).ToArray();
    }

    public int Find(int value)
    {
        while (parents[value] != value)
        {
            parents[value] = parents[parents[value]];
            value = parents[value];
        }

        return value;
    }

    public bool Join(int first, int second)
    {
        first = Find(first);
        second = Find(second);
        if (first == second)
        {
            return false;
        }

        parents[Math.Max(first, second)] = Math.Min(first, second);
        return true;
    }
}
