namespace Echo.Models;

public sealed class QualityStatistics
{
    public double? ProcessingSeconds
    {
        get; set;
    }
    public Dictionary<string, double> StageSeconds { get; set; } = [];
    public int Version { get; set; } = 1;
    public int SparsePoints
    {
        get; set;
    }
    public int EvaluatedObservations
    {
        get; set;
    }
    public double? MedianReprojectionError
    {
        get; set;
    }
    public double? P95ReprojectionError
    {
        get; set;
    }
    public string ErrorUnit { get; set; } = "pixels at 1000-pixel image width";
    public int[] ErrorHistogram { get; set; } = new int[9];
    public int ConnectedComponents
    {
        get; set;
    }
    public int ConnectionCount
    {
        get; set;
    }
    public List<QualityConnection> Connections { get; set; } = [];
    public List<QualityPhotoStatistics> Photos { get; set; } = [];
    public BundleReport? Bundle
    {
        get; set;
    }
    public SurveyControlReport? Survey
    {
        get; set;
    }
    public string? CaptureStart
    {
        get; set;
    }
    public string? CaptureEnd
    {
        get; set;
    }
    public string? SettingsJson
    {
        get; set;
    }
}
