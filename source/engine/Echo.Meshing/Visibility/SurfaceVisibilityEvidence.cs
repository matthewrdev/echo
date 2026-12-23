using Echo.Geometry;
using Echo.Meshing.Geometry;

namespace Echo.Meshing.Visibility;

internal static class SurfaceVisibilityEvidence
{
    // The ordinary visibility pass can collect different witnesses at each
    // sample. Before punching through a completed sheet, require three views
    // which each see empty space across the whole face.
    public static bool ConfirmsOpening(SurfaceTriangle triangle, IReadOnlyList<DepthView> views,
        double relativeTolerance, double voxelSize)
    {
        var centre = (triangle.A + triangle.B + triangle.C) / 3;
        var normal = (triangle.B - triangle.A).Cross(triangle.C - triangle.A).Unit;
        var ab = (triangle.A + triangle.B) * .5;
        var bc = (triangle.B + triangle.C) * .5;
        var ca = (triangle.C + triangle.A) * .5;
        var witnesses = 0;
        foreach (var view in views)
        {
            // Grazing views can see past a crest without looking through
            // the rock. Require at least half of the face's projected area.
            var ray = centre - view.Centre;
            var offset = Math.Abs(ray.Dot(normal));
            if (offset * offset < .25 * ray.Dot(ray) || !SeesThrough(view, centre, offset, relativeTolerance, voxelSize))
            {
                continue;
            }

            var acrossEdges = SeesThrough(view, ab, offset, relativeTolerance, voxelSize)
                && SeesThrough(view, bc, offset, relativeTolerance, voxelSize)
                && SeesThrough(view, ca, offset, relativeTolerance, voxelSize);
            var acrossFace = acrossEdges && SeesThrough(view, triangle.A, offset, relativeTolerance, voxelSize)
                && SeesThrough(view, triangle.B, offset, relativeTolerance, voxelSize)
                && SeesThrough(view, triangle.C, offset, relativeTolerance, voxelSize);
            if (acrossFace && HasVerifiedBackground(view, centre, views, relativeTolerance))
            {
                witnesses++;
                if (witnesses >= 3)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Check the actual point behind the opening. Cameras looking through
    // the same hole can see different parts of the background. Project
    // each hit into its own supporting views and then back to its source.
    private static bool HasVerifiedBackground(DepthView source, V3 centre,
        IReadOnlyList<DepthView> views, double relativeTolerance)
    {
        var hit = source.Observe(centre, relativeTolerance);
        var ray = centre - source.Centre;
        var background = centre + ray * (hit.Distance / hit.CameraDepth);
        var expected = CameraGeometry.Rotate(source.Inverse, ray) / hit.CameraDepth;
        var support = 0;
        foreach (var other in views)
        {
            if (ReferenceEquals(source, other) || !other.TrySurfacePoint(background, relativeTolerance, out var measured))
            {
                continue;
            }

            var actual = CameraGeometry.Rotate(source.Inverse, measured - source.Centre);
            if (!(actual.Z > 0))
            {
                continue;
            }

            var dx = (actual.X / actual.Z - expected.X) * source.Focal;
            var dy = (actual.Y / actual.Z - expected.Y) * source.Focal;
            if (dx * dx + dy * dy <= 2.25 && ++support >= 2)
            {
                return true;
            }
        }

        return false;
    }

    private static bool SeesThrough(DepthView view, V3 point, double offset, double relativeTolerance, double voxelSize)
    {
        var observation = view.Observe(point, relativeTolerance);
        if (!observation.IsValid || !observation.HasFullCoverage)
        {
            return false;
        }

        // A grazing ray can travel far along a wall for a tiny change in
        // surface position. Convert its axial residual to normal separation.
        var depth = observation.CameraDepth;
        var tolerance = Math.Max(depth * relativeTolerance * 2, depth / view.Focal * 4);
        var separation = observation.Distance * offset / depth;
        return observation.Distance > tolerance && separation > voxelSize * 2;
    }

    public static bool Contradicts(SurfaceTriangle triangle, IReadOnlyList<DepthView> views, double relativeTolerance)
    {
        // One sample near a depth edge must not punch a triangle-sized hole.
        // Require coherent empty-space evidence across the face footprint.
        return Contradicts((triangle.A + triangle.B + triangle.C) / 3, views, relativeTolerance)
            && Contradicts((triangle.A + triangle.B) * .5, views, relativeTolerance)
            && Contradicts((triangle.B + triangle.C) * .5, views, relativeTolerance)
            && Contradicts((triangle.C + triangle.A) * .5, views, relativeTolerance);
    }

    private static bool Contradicts(V3 point, IReadOnlyList<DepthView> views, double relativeTolerance)
    {
        var supporting = 0.0;
        var contradicted = 0.0;
        var freeSpace = 0;
        foreach (var view in views)
        {
            var observation = view.Observe(point, relativeTolerance);
            if (!observation.IsValid)
            {
                continue;
            }

            var tolerance = Math.Max(observation.CameraDepth * relativeTolerance * 2,
                observation.CameraDepth / view.Focal * 4);
            // Precision weighting prevents distant flight passes from
            // outvoting a closer, more precise surface measurement.
            var precision = 1 / (tolerance * tolerance);
            if (Math.Abs(observation.Distance) <= tolerance)
            {
                supporting += precision;
            }
            else if (observation.HasFullCoverage && observation.Distance > tolerance)
            {
                freeSpace++;
                contradicted += precision;
            }
        }

        // Missing and occluded depth remain neutral.
        return freeSpace >= 3 && contradicted > supporting;
    }
}
