namespace Echo.Meshing.Volumes;

// Fusion stores columns along the dominant viewing axis. Validate that ordering
// before using column offsets. Unordered inputs retain the general hash index.
internal readonly record struct VolumeRunLayout(VolumeRunAxis Axis, int MinX, int MinY, int Width, int Height, int RunCount)
{
    public int Columns => Width * Height;

    public Grid ToColumn(Grid key) => Axis switch
    {
        VolumeRunAxis.X => new Grid(key.Y, key.Z, key.X),
        VolumeRunAxis.Y => new Grid(key.X, key.Z, key.Y),
        _ => key
    };

    public Grid ToWorld(int x, int y, int z) => Axis switch
    {
        VolumeRunAxis.X => new Grid(z, x, y),
        VolumeRunAxis.Y => new Grid(x, z, y),
        _ => new Grid(x, y, z)
    };
}
