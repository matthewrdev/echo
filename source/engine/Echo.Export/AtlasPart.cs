using Echo.Models;

namespace Echo.Export;

internal sealed class AtlasPart
{
    public Surface Mesh { get; } = new();
    public List<double[]> Uvs { get; } = [];
    public byte[] Image { get; set; } = [];
    public int X
    {
        get; set;
    }
    public int Y
    {
        get; set;
    }
    public int Width
    {
        get; set;
    }
    public int Height
    {
        get; set;
    }
}
