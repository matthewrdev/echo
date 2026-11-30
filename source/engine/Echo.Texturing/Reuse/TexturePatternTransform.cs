using Echo.Texturing.Charts;

namespace Echo.Texturing.Reuse;

internal static class TexturePatternTransform
{
    public static TextureCoordinate Rotate(double u, double v, int quarterTurns) => quarterTurns switch
    {
        1 => new TextureCoordinate(1 - v, u),
        2 => new TextureCoordinate(1 - u, 1 - v),
        3 => new TextureCoordinate(v, 1 - u),
        _ => new TextureCoordinate(u, v)
    };
}
