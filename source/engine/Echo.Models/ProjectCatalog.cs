namespace Echo.Models;

public sealed class ProjectCatalog
{
    public List<ProjectArtifact> Artifacts { get; set; } = [new() { Id = "default", Name = "Default" }];
    public List<ProjectGeoPolygon> GeoPolygons { get; set; } = [];
    public List<ProjectTerrainLayer> TerrainLayers { get; set; } = [];
    public string? ActiveArtifactId
    {
        get; set;
    }
}
