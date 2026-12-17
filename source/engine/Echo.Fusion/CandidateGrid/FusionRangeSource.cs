namespace Echo.Fusion;

// A shifted view keeps the four halo inputs on one backing array.
internal readonly record struct FusionRangeSource(GridSpan[] Spans, int ShiftX, int ShiftY)
{
    public GridSpan At(int index)
    {
        var value = Spans[index];
        return new GridSpan(value.X + ShiftX, value.Y + ShiftY, value.FirstZ, value.LastZ);
    }

    public int LowerBound(long x)
    {
        var first = 0;
        var end = Spans.Length;
        var target = x - ShiftX;
        while (first < end)
        {
            var mid = first + (end - first) / 2;
            if (Spans[mid].X < target)
            {
                first = mid + 1;
            }
            else
            {
                end = mid;
            }
        }

        return first;
    }
}
