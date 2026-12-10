using SkiaSharp;

namespace Echo.Texturing.Reuse;

/// <summary>A vegetation island's mean colour and the largest square of its pixels that can serve as a swatch.</summary>
internal sealed record TextureVegetationIsland(int Index, SKColor Mean, int SquareSide, int SquareLeft, int SquareTop);
