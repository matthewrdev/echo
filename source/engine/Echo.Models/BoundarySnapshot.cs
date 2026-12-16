namespace Echo.Models;

public sealed class BoundarySnapshot
{
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public string Retrieved { get; set; } = "";
    public List<List<GpsPolygonVertex>> Rings { get; set; } = [];
}
