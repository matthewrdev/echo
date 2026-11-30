using Echo.Texturing.Rasterization;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

public sealed class TextureIslandPattern
{
    private readonly SKColor[] pixels;
    private readonly int width;
    private readonly int height;
    private readonly double offsetX;
    private readonly double offsetY;

    internal TextureIslandPattern(SKColor[] pixels, int width, int height, double offsetX, double offsetY,
        double extentX, double extentY)
    {
        this.pixels = pixels;
        this.width = width;
        this.height = height;
        this.offsetX = offsetX;
        this.offsetY = offsetY;
        ExtentX = extentX;
        ExtentY = extentY;
        var red = 0;
        var green = 0;
        var blue = 0;
        for (var y = 0; y < 5; y++)
        {
            for (var x = 0; x < 5; x++)
            {
                var colour = Sample(x / 4d, y / 4d);
                red += colour.Red;
                green += colour.Green;
                blue += colour.Blue;
            }
        }

        Mean = new SKColor((byte)(red / 25), (byte)(green / 25), (byte)(blue / 25));
    }

    public double ExtentX
    {
        get;
    }
    public double ExtentY
    {
        get;
    }
    public SKColor Mean
    {
        get;
    }

    public SKColor Sample(double u, double v) => TextureSampling.Bilinear(pixels, width, height,
        offsetX + Math.Clamp(u, 0, 1) * ExtentX, offsetY + Math.Clamp(v, 0, 1) * ExtentY);

}
