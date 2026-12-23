using Echo.Geometry;
using Echo.Meshing.Visibility;

namespace Echo.Meshing.Boundary;

internal static class SubjectObservations
{
    public static SubjectField? Estimate(MeshDepthContext context, CancellationToken cancellation, bool guide = false)
    {
        var samples = new List<SubjectFootprint>();
        var values = new List<double>(121);
        foreach (var view in context.Views)
        {
            cancellation.ThrowIfCancellationRequested();
            var map = view.Map;
            var cx = map.Width / 2;
            var cy = map.Height / 2;
            var stride = Math.Min(map.Width, map.Height) / 24;
            if (stride < 1 || !(view.Focal > 0))
            {
                continue;
            }

            values.Clear();
            for (var y = -5; y <= 5; y++)
            {
                for (var x = -5; x <= 5; x++)
                {
                    var value = map.DepthAt((cy + y * stride) * map.Width + cx + x * stride);
                    if (value > 0 && double.IsFinite(value))
                    {
                        values.Add(value);
                    }
                }
            }

            if (values.Count < 20)
            {
                continue;
            }

            values.Sort();
            var range = values[values.Count / 2];
            var centre = view.Point(cx, cy, range);
            var direction = (centre - view.Centre).Unit;
            var footprint = range * Math.Min(map.Width, map.Height) / view.Focal;
            var photo = context.Photos[view.Camera.ImageId];
            var density = view.Focal * photo.Width / (map.Width * range);
            var incidence = .6;
            var right = view.Point(cx + stride, cy, map.DepthAt(cy * map.Width + cx + stride));
            var middle = view.Point(cx, cy, map.DepthAt(cy * map.Width + cx));
            var down = view.Point(cx, cy + stride, map.DepthAt((cy + stride) * map.Width + cx));
            var normal = (right - middle).Cross(down - middle);
            if (normal.Length > 0 && (right - middle).Length + (down - middle).Length < footprint * .35)
            {
                incidence = Math.Clamp(Math.Abs(normal.Unit.Dot(direction)), .25, 1);
            }

            samples.Add(new SubjectFootprint(centre, direction, footprint, density, incidence));
        }

        return samples.Count >= Math.Max(3, context.Views.Length / 2) ? new SubjectField(samples, context, cancellation, guide) : null;
    }

    // Scan the wider frame for real continuations of the subject. A valid
    // patch needs a stable local tangent, not just one far background pixel.
    public static IEnumerable<V3> Sample(DepthView view, double width)
    {
        var map = view.Map;
        var stride = Math.Max(1, Math.Min(map.Width, map.Height) / 18);
        var step = Math.Max(1, stride / 6);
        for (var y = step; y < map.Height - step; y += stride)
        {
            for (var x = step; x < map.Width - step; x += stride)
            {
                var index = y * map.Width + x;
                var range = map.DepthAt(index);
                var span = range * Math.Min(map.Width, map.Height) / view.Focal;
                if (!(span > 0 && span <= width * 3.5))
                {
                    continue;
                }

                var centre = view.Point(x, y, range);
                var left = view.Point(x - step, y, map.DepthAt(index - step));
                var right = view.Point(x + step, y, map.DepthAt(index + step));
                var above = view.Point(x, y - step, map.DepthAt(index - step * map.Width));
                var below = view.Point(x, y + step, map.DepthAt(index + step * map.Width));
                var tolerance = 1.5 * step * range / view.Focal;
                var smooth = (left + right - centre * 2).Length < tolerance
                    && (above + below - centre * 2).Length < tolerance;
                if (!smooth)
                {
                    continue;
                }

                var normal = (right - left).Cross(below - above);
                var ray = centre - view.Centre;
                if (Math.Abs(ray.Dot(normal)) > .55 * ray.Length * normal.Length)
                {
                    yield return centre;
                }
            }
        }
    }
}
