namespace Echo.Models;

public sealed class PerformanceTraceDocument
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<PerformancePowerSample>? PowerSamples
    {
        get; set;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<PerformancePrioritySample>? PrioritySamples
    {
        get; set;
    }
    public PhotoLinkingTrace? PhotoLinking
    {
        get; set;
    }
    public int SchemaVersion { get; set; } = 1;
    public PerformanceTraceSummary Summary { get; set; } = new();
    public List<PerformanceSpan> Spans { get; set; } = [];
    public List<PerformanceStatistic> Statistics { get; set; } = [];
    public List<PerformanceMeasurement> Measurements { get; set; } = [];
}
