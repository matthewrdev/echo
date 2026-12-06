namespace Echo.Models;

public sealed class ProjectArtifact
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled artefact";
    public List<string>? ImageIds
    {
        get; set;
    }
    public List<string>? GeoPolygonIds
    {
        get; set;
    }
    public string? GeoPolygonId
    {
        get; set;
    }
    public Settings? Settings
    {
        get; set;
    }
    public List<string>? FilterInputImageIds
    {
        get; set;
    }
    public List<ProjectArtifactFilter> Filters { get; set; } = [];
    public Dictionary<string, string> Metadata { get; set; } = [];
}
