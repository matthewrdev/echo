namespace Echo.Models;

public sealed class ProjectGeoPolygon
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled polygon";
    public List<GpsPolygonVertex> Vertices { get; set; } = [];
}
