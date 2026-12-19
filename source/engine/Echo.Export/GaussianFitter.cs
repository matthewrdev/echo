using Echo.Geometry;

namespace Echo.Export;

internal static class GaussianFitter
{
    // Estimate a tangent frame using two independent local directions. Source batches
    // bound scratch memory independently of the dense cloud's total size.
    public static GaussianSplat Fit(GeographicCloudPoint[] batch, int index, double spacing)
    {
        var center = batch[index].Position;
        var first = default(V3);
        var second = default(V3);
        var nearest = double.PositiveInfinity;
        var next = double.PositiveInfinity;
        var low = Math.Max(0, index - 16);
        var high = Math.Min(batch.Length, index + 17);
        for (var i = low; i < high; i++)
        {
            var delta = batch[i].Position - center;
            var distance = delta.Dot(delta);
            if (distance > 0 && distance < nearest)
            {
                first = delta;
                nearest = distance;
            }
        }

        for (var i = low; i < high; i++)
        {
            var delta = batch[i].Position - center;
            var distance = delta.Dot(delta);
            var dot = delta.Dot(first);
            if (distance < next && dot * dot < 0.75 * distance * nearest)
            {
                second = delta;
                next = distance;
            }
        }

        var normal = first.Cross(second).Unit;
        var radius = Math.Clamp(Math.Sqrt(nearest) * 0.75, spacing * 0.2, spacing * 2);
        return new GaussianSplat((float)radius, normal.Z < 0 ? normal * -1 : normal);
    }

    public static ulong SortKey(V3 point, V3 minimum, double scale)
    {
        return Spread((uint)((point.X - minimum.X) * scale))
            | (Spread((uint)((point.Y - minimum.Y) * scale)) << 1)
            | (Spread((uint)((point.Z - minimum.Z) * scale)) << 2);
    }

    private static ulong Spread(uint value)
    {
        ulong result = value & 0xffff;
        result = (result | result << 16) & 0x0000ff0000ff;
        result = (result | result << 8) & 0x00f00f00f00f;
        result = (result | result << 4) & 0x0c30c30c30c3;
        return (result | result << 2) & 0x249249249249;
    }
}
