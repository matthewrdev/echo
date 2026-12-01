namespace Echo.Texturing.Layout;

internal sealed class TextureResolutionPlan
{
    public TextureResolutionPlan(int size, int gutter, int packingDivisor)
    {
        if (packingDivisor is not (0 or 1 or 2 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(packingDivisor), "Choose automatic, 1:1, 1:2 or 1:4 packing.");
        }

        MinimumSize = packingDivisor == 0 ? Math.Min(2048, size) : size / packingDivisor;
        Scale = (double)size / MinimumSize;
        MinimumGutter = Math.Max(1, (int)Math.Ceiling(gutter / Scale));
        Gutter = (int)(MinimumGutter * Scale);
    }

    public int MinimumSize
    {
        get;
    }
    public int MinimumGutter
    {
        get;
    }
    public int Gutter
    {
        get;
    }
    public double Scale
    {
        get;
    }
}
