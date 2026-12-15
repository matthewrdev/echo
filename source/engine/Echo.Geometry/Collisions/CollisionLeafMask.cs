namespace Echo.Geometry;

// Each byte describes one leaf face relative to the three midpoint planes.
// Only strict separation rejects a face. Keep the original epsilon on the
// indexed geometry and leave every ambiguous case to the exact predicate.
internal static class CollisionLeafMask
{
    public static ulong Pack(ReadOnlySpan<CollisionLeafBounds> bounds, V3 low, V3 high)
    {
        var pivot = low * .5 + high * .5;
        var mask = 0UL;
        for (var i = 0; i < bounds.Length; i++)
        {
            var face = bounds[i];
            var bits = (face.High.X + 1e-8 < pivot.X ? 1 : 0) | (face.Low.X - 1e-8 > pivot.X ? 2 : 0)
                | (face.High.Y + 1e-8 < pivot.Y ? 4 : 0) | (face.Low.Y - 1e-8 > pivot.Y ? 8 : 0)
                | (face.High.Z + 1e-8 < pivot.Z ? 16 : 0) | (face.Low.Z - 1e-8 > pivot.Z ? 32 : 0);
            mask |= (ulong)(byte)bits << (8 * i);
        }

        return mask;
    }

    public static ulong Reject(in TriangleCollisionNode node, V3 low, V3 high)
    {
        var pivot = node.Minimum * .5 + node.Maximum * .5;
        var bits = (low.X > pivot.X ? 1 : 0) | (high.X < pivot.X ? 2 : 0)
            | (low.Y > pivot.Y ? 4 : 0) | (high.Y < pivot.Y ? 8 : 0)
            | (low.Z > pivot.Z ? 16 : 0) | (high.Z < pivot.Z ? 32 : 0);
        return node.Separation & ((ulong)(byte)bits * 0x0101010101010101UL);
    }
}
