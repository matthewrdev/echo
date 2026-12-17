namespace Echo.Matching;

// Reject only pairs that would fail FrustumOverlap's initial sphere test.
// Mixed datums and missing poses still need the unrestricted GPS search.
internal sealed class CaptureRangeIndex
{
    private readonly int[] available;
    private readonly double[] coordinates = [];
    private readonly double maxRadius;
    private readonly double maxError;
    private readonly bool useX;

    public CaptureRangeIndex(CapturePrior[] priors, bool[] enabled, bool useFrusta)
    {
        available = Enumerable.Range(0, priors.Length).Where(i => enabled[i] && priors[i].Position != null).ToArray();
        if (!useFrusta || available.Length < 64)
        {
            return;
        }

        var datum = priors[available[0]].Position!.AltitudeDatum;
        if (available.Any(i => priors[i].Frustum == null || priors[i].Position!.AltitudeDatum != datum))
        {
            return;
        }

        maxRadius = available.Max(i => priors[i].Frustum!.Radius);
        maxError = available.Max(i => priors[i].Frustum!.Uncertainty);
        var dx = available.Max(i => priors[i].Centre.X) - available.Min(i => priors[i].Centre.X);
        var dz = available.Max(i => priors[i].Centre.Z) - available.Min(i => priors[i].Centre.Z);
        useX = dx >= dz;
        coordinates = available.Select(i => useX ? priors[i].Centre.X : priors[i].Centre.Z).ToArray();
        Array.Sort(coordinates, available);
    }

    public ReadOnlySpan<int> Candidates(CapturePrior source, out bool excludedDisjoint)
    {
        excludedDisjoint = false;
        if (coordinates.Length == 0)
        {
            return available;
        }

        var view = source.Frustum!;
        var centre = useX ? view.Centre.X : view.Centre.Z;
        var radius = view.Radius + maxRadius + (view.Uncertainty + maxError);
        // Expand both bounds to include ties and roundoff in the distance test.
        var margin = Math.Max(1, Math.Abs(centre) + radius) * 1e-12;
        var first = LowerBound(centre - radius - margin);
        var end = LowerBound(centre + radius + margin);
        excludedDisjoint = first > 0 || end < available.Length;
        return available.AsSpan(first, end - first);
    }

    private int LowerBound(double value)
    {
        var low = 0;
        var high = coordinates.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (coordinates[middle] < value)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
