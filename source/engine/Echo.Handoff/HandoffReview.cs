namespace Echo.Handoff;

public sealed class HandoffReview
{
    public string? CreatedUtc
    {
        get; set;
    }
    public string? Status
    {
        get; set;
    }
    public List<string> Warnings { get; set; } = [];
    public List<string> CompletedStages { get; set; } = [];
    public int Version { get; set; } = 1;
    public Echo.Models.QualityStatistics? Quality
    {
        get; set;
    }
    public string ProjectId { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string RunId { get; set; } = "";
    public Echo.Models.GeoPosition? Origin
    {
        get; set;
    }
    public string Frame { get; set; } = "";
    public bool Georeferenced
    {
        get; set;
    }
    public List<HandoffCamera> Cameras { get; set; } = [];
    public List<double[]> Points { get; set; } = [];
    public List<string[]>? PointPhotos
    {
        get; set;
    }
    public List<HandoffPhoto> Photos { get; set; } = [];
    public long ModelBytes
    {
        get; set;
    }
    public string? ModelSha256
    {
        get; set;
    }
}
