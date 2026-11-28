namespace Echo.Mobile;

public sealed class MobileGuidanceWarp
{
    public double[] Matrix { get; init; } = [];
    public int InlierCount
    {
        get; init;
    }
    public double MedianErrorPixels
    {
        get; init;
    }
}
