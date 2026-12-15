namespace Echo.Simplification;

internal sealed class CollapseNeighbourhood
{
    public int Vertex
    {
        get; set;
    }
    public LocalSet<int> Neighbours { get; } = new();
    public bool Measured
    {
        get; set;
    }
}
