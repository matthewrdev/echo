namespace Echo.Models;

public sealed class ProjectArtifactFilter
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "geographic";
    public bool Enabled { get; set; } = true;
    public List<string> PolygonIds { get; set; } = [];
    public string PolygonMode { get; set; } = "frustumIntersection";
    public List<string> ImageSets { get; set; } = [];
    public BoundarySnapshot? Boundary
    {
        get; set;
    }
    public double? BufferMetres
    {
        get; set;
    }
    public string? DemSourceId
    {
        get; set;
    }
    public double RangeMetres { get; set; } = 2000;
    public double ClearanceMetres { get; set; } = 5;
    public double? CameraHeightOffsetMetres
    {
        get; set;
    }
}
