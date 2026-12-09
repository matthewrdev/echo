using Echo.Geometry;
using Echo.Models;

namespace Echo.SceneSemantics;

/// <summary>The photograph a dense-cloud view index refers to, with its labels.</summary>
public sealed class CloudSemanticSource
{
    public CloudSemanticSource(CameraProjector projector, int width, int height, SemanticMap map)
    {
        Projector = projector;
        Width = width;
        Height = height;
        Map = map;
    }

    public CameraProjector Projector
    {
        get;
    }

    public int Width
    {
        get;
    }

    public int Height
    {
        get;
    }

    public SemanticMap Map
    {
        get;
    }
}
