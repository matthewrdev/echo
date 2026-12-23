namespace Echo.Meshing.Boundary;

// One byte per triangle in both resident and paged work buffers.
internal sealed class BoundaryFaceFlags
{
    private BoundaryFaceFlags()
    {
    }

    public const byte Fringe = 1;
    public const byte Branch = 2;
    public const byte Tip = 4;
    public const byte Supported = 8;
    public const byte Visited = 16;
    public const byte Remove = 32;
    public const byte Removed = 64;
    public const byte Queued = 128;
}
