namespace Echo.Meshing.Geometry;

internal static class SurfaceEdgeHash
{
    // Extraction numbers neighbouring vertices together. Keep short edges in
    // nearby buckets while spreading long edges and high-valence fans.
    public static uint Bucket(SurfaceEdge edge)
    {
        unchecked
        {
            var distance = (uint)(edge.B - edge.A);
            var near = (distance * 0x9e3779b9u) >> 26;
            var far = (distance >> 8) * 0x85ebca6bu;
            return (uint)edge.A * 2 + near + far;
        }
    }
}
