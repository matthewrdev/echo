using SkiaSharp;

namespace Echo.Texturing.Reuse;

public sealed record TextureSharedSwatch(SKRect Bounds, SKColor Colour, TextureIslandPattern? Pattern = null, int QuarterTurns = 0);
