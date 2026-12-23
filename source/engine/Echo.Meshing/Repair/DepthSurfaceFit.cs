using Echo.Geometry;

namespace Echo.Meshing.Repair;

// A local point-to-plane L1 solve. Each camera contributes one signed
// displacement along the welded normal, independent of its pixel density.
internal static class DepthSurfaceFit
{
    public static V3? Step(V3 point, V3 normal, IReadOnlyList<DepthView> views, double voxel, double tolerance)
    {
        Span<double> offsets = views.Count <= 512 ? stackalloc double[views.Count] : new double[views.Count];
        var count = 0;
        var empty = 0;
        var limit = 2 * voxel;
        foreach (var view in views)
        {
            var ray = point - view.Centre;
            var projection = ray.Dot(normal);
            if (projection >= -.5 * ray.Length)
            {
                continue;
            }

            var sample = view.Observe(point, tolerance);
            if (!sample.IsValid || !sample.HasFullCoverage)
            {
                continue;
            }

            var offset = projection * sample.Distance / sample.CameraDepth;
            if (offset < -limit)
            {
                empty++;
            }
            else if (offset <= limit)
            {
                offsets[count++] = offset;
            }
        }

        if (count < 3 || empty >= count)
        {
            return null;
        }

        offsets = offsets[..count];
        offsets.Sort();
        var median = (offsets[count / 2] + offsets[(count - 1) / 2]) * .5;
        if (Math.Abs(median) < voxel * .01)
        {
            return null;
        }

        // Reproject the proposed position. A split foreground/background
        // vote must not move a vertex into the empty space between layers.
        var step = normal * median;
        var candidate = point + step;
        var agreeing = 0;
        var originalError = 0d;
        var fittedError = 0d;
        foreach (var view in views)
        {
            var ray = point - view.Centre;
            var projection = ray.Dot(normal);
            if (projection >= -.5 * ray.Length)
            {
                continue;
            }

            var before = view.Observe(point, tolerance);
            if (!before.IsValid || !before.HasFullCoverage)
            {
                continue;
            }

            var initial = Math.Abs(projection * before.Distance / before.CameraDepth);
            if (initial > limit)
            {
                continue;
            }

            var after = view.Observe(candidate, tolerance);
            var error = after.IsValid && after.HasFullCoverage
                ? Math.Abs((projection + median) * after.Distance / after.CameraDepth) : limit;
            originalError += initial;
            fittedError += Math.Min(limit, error);
            if (error <= voxel * .75)
            {
                agreeing++;
            }
        }

        var consensus = agreeing >= 3 && agreeing * 2 > count;
        return consensus && fittedError < originalError * .9 ? step : null;
    }
}
