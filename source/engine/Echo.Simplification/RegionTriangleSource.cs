using Echo.Geometry;

namespace Echo.Simplification;

// Only triangles touching the overlap of two region bounds can cross their join.
internal sealed class RegionTriangleSource : ITriangleGeometrySource
{
    private readonly ITriangleGeometrySource source;
    private readonly CollapseRegionBounds region;
    private readonly V3 minimum;
    private readonly V3 maximum;

    public RegionTriangleSource(ITriangleGeometrySource source, CollapseRegionBounds region, V3 minimum, V3 maximum)
    {
        this.source = source;
        this.region = region;
        this.minimum = minimum;
        this.maximum = maximum;
    }

    public int Count => region.Count;

    public TriangleGeometry? Read(int face)
    {
        if (source.Read(region.Start + face) is not { } triangle)
        {
            return null;
        }

        var low = triangle.Minimum;
        var high = triangle.Maximum;
        var x = low.X <= maximum.X + 1e-8 && high.X >= minimum.X - 1e-8;
        var y = low.Y <= maximum.Y + 1e-8 && high.Y >= minimum.Y - 1e-8;
        var z = low.Z <= maximum.Z + 1e-8 && high.Z >= minimum.Z - 1e-8;
        return x && y && z ? triangle : null;
    }
}
