using Echo.Models;

namespace Echo.Depth;

public static class SubjectDistanceFilter
{
    public static DepthMap ForGeometry(DepthMap map, SubjectCoverage? coverage)
    {
        if (coverage == null)
        {
            return map;
        }

        return new DepthMap
        {
            ImageId = map.ImageId,
            Width = map.Width,
            Height = map.Height,
            Samples = new SubjectDepthSamples(map, coverage)
        };
    }

    public static DepthSearchRange Limit(DepthSearchRange range, SubjectDistancePlan plan)
    {
        if (!plan.MaximumDistance.HasValue || range.Far <= plan.MaximumDistance.Value)
        {
            return range;
        }

        var far = plan.MaximumDistance.Value;
        var outside = range.Near >= far;
        return range with
        {
            Near = outside ? far * .02 : range.Near,
            Far = far,
            Median = Math.Min(range.Median, far),
            Source = range.Source + "; " + plan.Source
        };
    }

    public static int Apply(DepthMap map, SubjectDistancePlan plan, CancellationToken cancellation)
    {
        if (!plan.MaximumDistance.HasValue)
        {
            return 0;
        }

        var removed = 0;
        for (var index = 0; index < map.Depth.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (map.Depth[index] > plan.MaximumDistance.Value)
            {
                map.Depth[index] = 0;
                map.Confidence[index] = 0;
                removed++;
            }
        }

        return removed;
    }
}
