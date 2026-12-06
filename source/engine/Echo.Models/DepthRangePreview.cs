namespace Echo.Models;

public sealed class DepthRangePreview
{
    public string? AlignmentRunId
    {
        get; init;
    }

    public string? UnavailableReason
    {
        get; init;
    }

    public bool IsMetric
    {
        get; init;
    }

    public int ImageCount
    {
        get; init;
    }

    public double? NearMinimum
    {
        get; init;
    }

    public double? NearMaximum
    {
        get; init;
    }

    public double? FarMinimum
    {
        get; init;
    }

    public double? FarMaximum
    {
        get; init;
    }

    public double? SubjectDistanceLimit
    {
        get; init;
    }

    public string SubjectDistanceSource
    {
        get; init;
    } = "";
}
