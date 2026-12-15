using Echo.Geometry;

namespace Echo.Simplification;

// Store geometry, never joined face IDs. Compaction changes IDs on every
// attempt. Broad conflicts fall back to the bounded full-band retry.
internal sealed class SeamConflicts
{
    private const int limit = 32;
    private readonly List<TriangleGeometry> witnesses = [];

    public bool IsLocal => witnesses.Count is > 0 and <= limit;

    public void Record(TriangleGeometry triangle)
    {
        if (witnesses.Count <= limit && !witnesses.Contains(triangle))
        {
            witnesses.Add(triangle);
        }
    }

    public bool Touches(TriangleGeometry triangle)
    {
        var low = triangle.Minimum;
        var high = triangle.Maximum;
        foreach (var witness in witnesses)
        {
            var minimum = witness.Minimum;
            var maximum = witness.Maximum;
            var x = high.X >= minimum.X - 1e-8 && low.X <= maximum.X + 1e-8;
            var y = high.Y >= minimum.Y - 1e-8 && low.Y <= maximum.Y + 1e-8;
            var z = high.Z >= minimum.Z - 1e-8 && low.Z <= maximum.Z + 1e-8;
            if (x && y && z)
            {
                return true;
            }
        }

        return false;
    }
}
