namespace Echo.Meshing.Volumes;

// Coordinates start at an isolated corner or at one end of a cut-off
// cube edge. U runs along the edge. V and W run across the cut.
internal readonly record struct VolumeCornerCut(int Origin, int Opposite, int U, int V, int W,
    int FarV = -1, int FarW = -1)
{
    public bool CanRemoveCentre(ReadOnlySpan<float> values)
    {
        var origin = (double)values[Origin];
        var opposite = (double)values[Opposite];
        if (origin == 0 || opposite == 0)
        {
            return false;
        }

        var t = origin / (origin - opposite);
        var v = origin / (origin - values[V]);
        var w = origin / (origin - values[W]);
        if (FarV < 0)
        {
            // The triangle intercepts the axes at u, v and w. Its plane
            // intersects the body diagonal where x/u + y/v + z/w = 1.
            var u = origin / (origin - values[U]);
            var intercept = 1 / (1 / u + 1 / v + 1 / w);
            return Math.Abs(t - intercept) * Math.Sqrt(3) <= VolumeFaceCrossing.Tolerance;
        }

        var far = (double)values[U];
        var farV = far / (far - values[FarV]);
        var farW = far / (far - values[FarW]);

        // Project along (0,1,1). Both triangulations cover the same convex
        // trapezoid in (x,y-z). Bound their separation with a slab parallel
        // to the plane through both near intercepts and the far V intercept.
        // Its residual is linear on each triangle, so only the fourth
        // intercept and the original fan centre can widen the slab.
        var corner = v * farW - w * farV;
        var centre = t * (v + w) - w * ((1 - t) * v + t * farV);
        var low = Math.Min(0, Math.Min(corner, centre));
        var high = Math.Max(0, Math.Max(corner, centre));
        return (high - low) * Math.Sqrt(2) <= VolumeFaceCrossing.Tolerance * (v + w);
    }
}
