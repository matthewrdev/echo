namespace Echo.Handoff;

public sealed class HandoffReview
{
    public int Version { get; set; } = 1;
    public string ProjectId { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string RunId { get; set; } = "";
    public string Frame { get; set; } = "";
    public bool Georeferenced
    {
        get; set;
    }
    public List<HandoffCamera> Cameras { get; set; } = [];
    public List<double[]> Points { get; set; } = [];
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
