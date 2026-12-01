namespace Echo.Models;

public sealed class FusionResolutionReport
{
    public double PixelFootprint
    {
        get; set;
    }
    public double RequestedVoxelSize
    {
        get; set;
    }
    public long MemoryBudgetBytes
    {
        get; set;
    }
    public int MaximumGridSamples
    {
        get; set;
    }
    public long CandidateSamples
    {
        get; set;
    }
    public bool MemoryLimited
    {
        get; set;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool WorkloadLimited
    {
        get; set;
    }
}
