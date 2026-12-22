namespace Echo.Meshing.Volumes;

// A and C span the tetrahedral face diagonal. A-B always crosses.
// The other crossing is either D-C (opposite side) or A-D (corner).
internal readonly record struct VolumeFaceCrossing(int A, int B, int C, int D, int Diagonal, int Endpoint, bool Corner)
{
    // Keep the local deviation below one third of the downstream
    // observed-surface simplification tolerance (0.15 voxels).
    internal const double Tolerance = .05;

    public bool IsStraight(ReadOnlySpan<float> values)
    {
        var a = (double)values[A];
        var b = (double)values[B];
        var c = (double)values[C];
        var d = (double)values[D];
        // Do not move a crossing welded to an exact lattice point.
        var touchesZero = a == 0 || b == 0 || c == 0 || d == 0;
        if (touchesZero)
        {
            return false;
        }

        // In face coordinates the original bend is at (t,t). Measure its
        // displacement from the chord at that same ordinate, in voxel units.
        var t = a / (a - c);
        var start = a / (a - b);
        if (Corner)
        {
            // The chord intercepts the two axes at start and side. Bound
            // the distance along the diagonal to its intersection with it.
            var side = a / (a - d);
            var intersection = start * side / (start + side);
            return Math.Abs(t - intersection) * Math.Sqrt(2) <= Tolerance;
        }

        var end = d / (d - c);
        return Math.Abs(t - (start + (end - start) * t)) <= Tolerance;
    }
}
