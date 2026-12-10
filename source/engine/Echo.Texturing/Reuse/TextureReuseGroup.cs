using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

internal sealed class TextureReuseGroup
{
    public TextureReuseGroup(SKColor colour)
    {
        Colour = colour;
    }

    public TextureReuseGroup(TextureIslandPattern pattern)
    {
        Pattern = pattern;
        Colour = pattern.Mean;
    }

    public TextureIslandPattern? Pattern
    {
        get;
    }
    public Dictionary<int, int> Rotations { get; } = [];

    /// <summary>Vegetation islands sharing an approximate photographed swatch rather than a matching appearance.</summary>
    public bool Vegetation
    {
        get; init;
    }

    public SKColor Colour
    {
        get;
    }
    public List<int> Islands { get; } = [];
    public TexturePatch Swatch { get; } = new();
}
