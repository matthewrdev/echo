using Echo.Geometry;

namespace Echo.Texturing.Adaptive;

internal sealed class ChartRegion
{
    private readonly V3 centre;
    private readonly V3 normal;
    private readonly double radius;

    public ChartRegion(List<int> members, ChartSurface surface, ChartCurvature curvature)
    {
        Members = members;
        var area = 0d;
        foreach (var face in members)
        {
            var weight = surface.Areas[face];
            centre += surface.Centres[face] * weight;
            normal += curvature.Normals[face] * weight;
            area += weight;
        }

        centre /= Math.Max(1e-15, area);
        normal = normal.Unit;
        radius = Math.Max(.5, Math.Sqrt(area / Math.PI));
    }

    public List<int> Members
    {
        get;
    }

    public double Cost(V3 point, V3 direction, bool original)
    {
        var distance = Math.Min(4, (point - centre).Length / radius);
        return (original ? 0 : 1) + .35 * distance * distance + .55 * (1 - normal.Dot(direction));
    }
}
