using Echo.Texturing.Charts;
using SkiaSharp;

namespace Echo.Texturing.Layout;

public sealed class TexturePatch
{
    public List<int[]> Triangles
    {
        get;
    } = [];
    public List<int> Faces
    {
        get;
    } = [];
    // Triangles and coordinates use UV vertex keys, which can be duplicated at
    // seams. An empty mapping retains the geometric keys used by legacy layouts.
    public Dictionary<int, int> SourceVertices
    {
        get;
    } = [];

    public int SourceVertex(int vertex) => SourceVertices.Count == 0 ? vertex : SourceVertices[vertex];

    public Dictionary<int, double[]> Coordinates
    {
        get;
    } = [];
    // Allocation classes from the smoothed chart groups; null when the builder
    // did not separate charts by that class and budgets must inspect faces.
    public bool? Inferred
    {
        get; set;
    }
    public bool? Vegetation
    {
        get; set;
    }
    public int QuarterTurns
    {
        get; set;
    }
    // Only used while building a layout. Stored coordinates already include this scale.
    internal double? DetailScale
    {
        get; set;
    }

    public SKRect Bounds
    {
        get; set;
    }
    public SKRect AtlasBounds
    {
        get; set;
    }

    public TextureCoordinate Coordinate(int vertex, int quarterTurns)
    {
        var point = Coordinates[vertex];
        var x = point[0] - Bounds.Left;
        var y = point[1] - Bounds.Top;
        return quarterTurns switch
        {
            1 => new TextureCoordinate(Bounds.Height - y, x),
            2 => new TextureCoordinate(Bounds.Width - x, Bounds.Height - y),
            3 => new TextureCoordinate(y, Bounds.Width - x),
            _ => new TextureCoordinate(x, y)
        };
    }
}
