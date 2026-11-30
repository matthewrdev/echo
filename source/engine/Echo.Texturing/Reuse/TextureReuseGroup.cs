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

    public SKColor Colour
    {
        get;
    }
    public List<int> Islands { get; } = [];
    public TexturePatch Swatch { get; } = new();
}
