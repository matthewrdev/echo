using Echo.Geometry;

namespace Echo.Texturing.Rasterization;

internal sealed class TextureCompletionSamples
{
    public TextureCompletionSamples(IList<int> weldedVertices)
    {
        WeldedVertices = weldedVertices;
        var vertexCount = weldedVertices.Count > 0 ? weldedVertices.Max() + 1 : 0;
        ColourSums = new V3[vertexCount];
        ColourWeights = new int[vertexCount];
    }

    public IList<int> WeldedVertices
    {
        get;
    }

    public V3[] ColourSums
    {
        get;
    }

    public int[] ColourWeights
    {
        get;
    }
}
