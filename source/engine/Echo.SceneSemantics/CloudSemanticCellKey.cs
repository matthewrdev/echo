namespace Echo.SceneSemantics;

/// <summary>Packs signed integer cell coordinates into one sortable key.</summary>
public static class CloudSemanticCellKey
{
    /// <summary>Returns false when the cell lies outside the ±2^20 cells a key can address.</summary>
    public static bool TryPack(double x, double y, double z, double cellSize, out long key)
    {
        return TryPack((long)Math.Floor(x / cellSize), (long)Math.Floor(y / cellSize), (long)Math.Floor(z / cellSize), out key);
    }

    public static bool TryPack(long x, long y, long z, out long key)
    {
        const long offset = 1L << 20;
        const long limit = 1L << 21;
        var cx = x + offset;
        var cy = y + offset;
        var cz = z + offset;
        var inside = cx >= 0 && cy >= 0 && cz >= 0 && cx < limit && cy < limit && cz < limit;
        key = inside ? (cx << 42) | (cy << 21) | cz : 0;
        return inside;
    }

    public static void Unpack(long key, out long x, out long y, out long z)
    {
        const long offset = 1L << 20;
        const long mask = (1L << 21) - 1;
        x = ((key >> 42) & mask) - offset;
        y = ((key >> 21) & mask) - offset;
        z = (key & mask) - offset;
    }
}
