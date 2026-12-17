namespace Echo.Texturing.Rasterization;

internal sealed class TextureTransferTables
{
    private readonly double[] decode = new double[256];
    private readonly byte[] encode = new byte[65536];

    public TextureTransferTables()
    {
        for (var value = 0; value < decode.Length; value++)
        {
            var srgb = value / 255.0;
            decode[value] = srgb <= .04045 ? srgb / 12.92 : Math.Pow((srgb + .055) / 1.055, 2.4);
        }

        for (var value = 0; value < encode.Length; value++)
        {
            var linear = value / 65535.0;
            var srgb = linear <= .0031308 ? linear * 12.92 : 1.055 * Math.Pow(linear, 1 / 2.4) - .055;
            encode[value] = (byte)Math.Clamp((int)Math.Round(srgb * 255), 0, 255);
        }
    }

    public ReadOnlySpan<double> Decode => decode;
    public ReadOnlySpan<byte> Encode => encode;
}
