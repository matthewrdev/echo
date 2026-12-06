namespace Echo.Models;

public sealed class ProjectDemSource
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled DEM";
    public string Source { get; set; } = "";
    public string VerticalDatum { get; set; } = "unknown";
    public string? ProviderId
    {
        get; set;
    }
    public string Attribution { get; set; } = "";
}
