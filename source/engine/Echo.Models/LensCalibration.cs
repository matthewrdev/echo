namespace Echo.Models;

public sealed class LensCalibration
{
    public RadialLens Lens
    {
        get; set;
    }
    public double FocalPixels
    {
        get; set;
    }
    public double RectifiedFocalPixels
    {
        get; set;
    }
    public int Width
    {
        get; set;
    }
    public int Height
    {
        get; set;
    }
    public List<string> ImageIds { get; set; } = [];
    public Dictionary<string, string> SourceHashes { get; set; } = [];

    public double[] OriginalPixel(double[] rectified)
    {
        var x = (rectified[0] - Width * .5) / RectifiedFocalPixels;
        var y = (rectified[1] - Height * .5) / RectifiedFocalPixels;
        var scale = FocalPixels * Lens.Scale(x * x + y * y);
        return [Width * .5 + x * scale, Height * .5 + y * scale];
    }

    public double[] Rectify(double[] pixel)
    {
        var x = (pixel[0] - Width * .5) / FocalPixels;
        var y = (pixel[1] - Height * .5) / FocalPixels;
        var radius = x * x + y * y;
        var factor = 1.0;
        for (var i = 0; i < 8; i++)
        {
            factor = 1 / Lens.Scale(radius * factor * factor);
        }

        return [Width * .5 + x * RectifiedFocalPixels * factor, Height * .5 + y * RectifiedFocalPixels * factor];
    }
}
