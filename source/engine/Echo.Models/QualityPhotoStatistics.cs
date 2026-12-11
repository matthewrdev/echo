namespace Echo.Models;

public sealed class QualityPhotoStatistics
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Camera { get; set; } = "";
    public int Width
    {
        get; set;
    }
    public int Height
    {
        get; set;
    }
    public bool Registered
    {
        get; set;
    }
    public int? DetectedFeatures
    {
        get; set;
    }
    public int Observations
    {
        get; set;
    }
    public double? MedianError
    {
        get; set;
    }
    public double? P95Error
    {
        get; set;
    }
    public double? InitialFocalPixels
    {
        get; set;
    }
    public double? RefinedFocalPixels
    {
        get; set;
    }
    public string CalibrationSource { get; set; } = "";
}
