namespace Echo.Models;

public sealed class PhotoTrimmingOptions
{
    public bool ReduceOverlap
    {
        get; set;
    }
    public double HorizontalPercent { get; set; } = 5;
    public double AltitudePercent { get; set; } = 2;
    public double DirectionPercent { get; set; } = 15;
    public double MinimumOverlapPercent { get; set; } = 85;
    public double MinimumSimilarityPercent { get; set; } = 92;
    public double MinimumCaptureLikenessPercent { get; set; } = 80;

    public void Validate()
    {
        ValidateRange(HorizontalPercent, .1, 25, "Horizontal separation");
        ValidateRange(AltitudePercent, .1, 25, "Altitude separation");
        ValidateRange(DirectionPercent, 1, 50, "Viewing direction");
        ValidateRange(MinimumOverlapPercent, 60, 99, "Minimum overlap");
        ValidateRange(MinimumSimilarityPercent, 80, 99.9, "Minimum image similarity");
        ValidateRange(MinimumCaptureLikenessPercent, 50, 99, "Minimum capture likeness");
    }

    private void ValidateRange(double value, double minimum, double maximum, string name)
    {
        if (!double.IsFinite(value) || value < minimum || value > maximum)
        {
            throw new EchoException($"{name} must be between {minimum} and {maximum} percent.", 2);
        }
    }
}
