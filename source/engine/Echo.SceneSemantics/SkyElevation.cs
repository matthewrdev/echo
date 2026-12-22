using Echo.Models;

namespace Echo.SceneSemantics;

internal readonly struct SkyElevation
{
    private const double MinSine = 0.08715574274765817; // sin(5 degrees)
    private readonly double horizontal;
    private readonly double vertical;
    private readonly double forward;
    private readonly double stepX;
    private readonly double stepY;
    private readonly int width;
    private readonly int height;

    public SkyElevation(CameraPose? pose, int photoWidth, int photoHeight, int width, int height)
    {
        var empty = width <= 0 || height <= 0;
        var badImage = photoWidth <= 0 || photoHeight <= 0;
        if (empty || badImage)
        {
            return;
        }

        if (pose?.Rotation is not { Length: 9 } r)
        {
            return;
        }

        if (!double.IsFinite(pose.FocalPixels) || pose.FocalPixels <= 0)
        {
            return;
        }

        var lengthSquared = r[3] * r[3] + r[4] * r[4] + r[5] * r[5];
        if (!(Math.Abs(lengthSquared - 1) < .0001))
        {
            return;
        }

        horizontal = r[3];
        vertical = r[4];
        forward = r[5];
        this.width = width;
        this.height = height;
        stepX = (double)photoWidth / width / pose.FocalPixels;
        stepY = (double)photoHeight / height / pose.FocalPixels;
    }

    public bool Allows(int index)
    {
        if (width == 0)
        {
            return false;
        }

        var x = (index % width + .5 - .5 * width) * stepX;
        var y = (index / width + .5 - .5 * height) * stepY;
        var up = horizontal * x + vertical * y + forward;
        return up > MinSine * Math.Sqrt(1 + x * x + y * y);
    }
}
