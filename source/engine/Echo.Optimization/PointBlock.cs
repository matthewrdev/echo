namespace Echo.Optimization;

internal sealed class PointBlock
{
    private readonly int[] slots;
    private readonly int[] active;
    private readonly BundleCrossTerm[] terms;
    private int count;

    public PointBlock(Track track, int[][] cameraIndices, int[] focalIndices, int radialIndex, int dimension, int[] lookup)
    {
        slots = new int[checked(track.Observations.Count * dimension)];
        var offset = 0;
        foreach (var observation in track.Observations)
        {
            cameraIndices[observation.Camera].CopyTo(slots, offset);
            slots[offset + 6] = focalIndices[observation.Camera];
            if (dimension == 9)
            {
                slots[offset + 7] = radialIndex;
                slots[offset + 8] = radialIndex + 1;
            }

            offset += dimension;
        }

        var keys = slots.Where(key => key >= 0).Distinct().Order().ToArray();
        for (var i = 0; i < keys.Length; i++)
        {
            lookup[keys[i]] = i;
        }

        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] >= 0)
            {
                slots[i] = lookup[slots[i]];
            }
        }

        active = new int[keys.Length];
        terms = new BundleCrossTerm[keys.Length];
    }

    public double[] H { get; } = new double[9];
    public double[] B { get; } = new double[3];
    public double[] Inverse { get; } = new double[9];
    public ReadOnlySpan<BundleCrossTerm> Cross => terms.AsSpan(0, count);
    public ReadOnlySpan<int> SortedSlots => active;

    public void Reset()
    {
        H.AsSpan().Clear();
        B.AsSpan().Clear();
        active.AsSpan().Fill(-1);
        count = 0;
    }

    public ref BundleCrossTerm GetCross(int offset, int row)
    {
        // A projection may disappear or return. Keep first-valid observation order
        // for point updates, including shared focal and radial parameters.
        ref var index = ref active[slots[offset]];
        if (index < 0)
        {
            index = count++;
            terms[index] = new BundleCrossTerm(row);
        }

        return ref terms[index];
    }
}
