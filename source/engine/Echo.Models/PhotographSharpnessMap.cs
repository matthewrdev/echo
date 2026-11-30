namespace Echo.Models;

public sealed class PhotographSharpnessMap
{
    private readonly float[] values;

    public PhotographSharpnessMap(int width, int height, float[] values)
    {
        Width = width;
        Height = height;
        this.values = values;
    }

    public int Width
    {
        get;
    }
    public int Height
    {
        get;
    }

    public double Sample(double u, double v)
    {
        var x = Math.Clamp(u * Width - .5, 0, Width - 1);
        var y = Math.Clamp(v * Height - .5, 0, Height - 1);
        var ix = (int)x;
        var iy = (int)y;
        var nx = Math.Min(ix + 1, Width - 1);
        var ny = Math.Min(iy + 1, Height - 1);
        var upper = values[iy * Width + ix] * (1 - x + ix) + values[iy * Width + nx] * (x - ix);
        var lower = values[ny * Width + ix] * (1 - x + ix) + values[ny * Width + nx] * (x - ix);
        return upper * (1 - y + iy) + lower * (y - iy);
    }
}
