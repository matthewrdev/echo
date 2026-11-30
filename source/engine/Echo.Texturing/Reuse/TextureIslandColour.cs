using SkiaSharp;

namespace Echo.Texturing.Reuse;

internal sealed record TextureIslandColour(SKColor Minimum, SKColor Maximum)
{
    public SKColor Centre => new((byte)((Minimum.Red + Maximum.Red) / 2),
        (byte)((Minimum.Green + Maximum.Green) / 2), (byte)((Minimum.Blue + Maximum.Blue) / 2));
}
