namespace Echo.Texturing.Seams;

internal sealed class TextureSeamBands
{
    private readonly List<int>[] starts;
    private readonly List<int>[] ends;
    private readonly SortedSet<int> active = [];
    private int nextBand;

    public TextureSeamBands(IReadOnlyList<TextureSeamPair> seams, int size, int rows, int width)
    {
        var count = (size + rows - 1) / rows;
        starts = new List<int>[count];
        ends = new List<int>[count];
        for (var index = 0; index < seams.Count; index++)
        {
            Add(seams[index].First, index * 2, size, rows, width);
            Add(seams[index].Second, index * 2 + 1, size, rows, width);
        }
    }

    // Two events per strip bound index storage even when long seams cross every
    // band. Sorted IDs retain the original seam/side accumulation order.
    public IEnumerable<int> Advance(int band)
    {
        if (band != nextBand++)
        {
            throw new InvalidOperationException("Seam bands must be visited in row order.");
        }

        if (ends[band] is { } expired)
        {
            foreach (var strip in expired)
            {
                active.Remove(strip);
            }
        }

        if (starts[band] is { } added)
        {
            foreach (var strip in added)
            {
                active.Add(strip);
            }
        }

        return active;
    }

    private void Add(TextureSeamTriangle triangle, int index, int size, int rows, int maximumWidth)
    {
        var width = Math.Min(maximumWidth, triangle.MaximumBlendWidth);
        if (width < .25)
        {
            return;
        }

        var top = Math.Min(triangle.A.Y, triangle.B.Y) - width;
        var bottom = Math.Max(triangle.A.Y, triangle.B.Y) + width;
        if (bottom < 0 || top >= size)
        {
            return;
        }

        var first = Math.Clamp((int)Math.Floor(top / rows), 0, starts.Length - 1);
        var last = Math.Clamp((int)Math.Floor(bottom / rows), 0, starts.Length - 1);
        (starts[first] ??= []).Add(index);
        if (last + 1 < ends.Length)
        {
            (ends[last + 1] ??= []).Add(index);
        }
    }
}
