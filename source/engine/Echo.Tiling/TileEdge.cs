namespace Echo.Tiling;

internal readonly record struct TileEdge(int First, int Second)
{
    public override int GetHashCode() => HashCode.Combine(First, Second);
}
