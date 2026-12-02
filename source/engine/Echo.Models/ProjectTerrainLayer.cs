namespace Echo.Models;

public sealed class ProjectTerrainLayer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled terrain";
    public string ElevationSource { get; set; } = "";
    public string? ImagerySource
    {
        get; set;
    }
    public Dictionary<string, string> Metadata { get; set; } = [];
}
