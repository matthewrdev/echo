using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;

namespace Echo.Meshing.Repair;

internal sealed class RefitTriangleSource : ITriangleGeometrySource
{
    private readonly Surface surface;
    private readonly SurfaceGeometryReader reader;
    private readonly IList<int> welded;
    private readonly IList<V3> positions;

    public RefitTriangleSource(Surface surface, IList<int> welded, IList<V3> positions)
    {
        this.surface = surface;
        reader = new SurfaceGeometryReader(surface);
        this.welded = welded;
        this.positions = positions;
    }

    public int Count => surface.Faces.Count;

    public TriangleGeometry? Read(int face)
    {
        var triangle = reader.Face(face);
        return new TriangleGeometry(positions[welded[triangle[0]]], positions[welded[triangle[1]]], positions[welded[triangle[2]]]);
    }

    public TriangleGeometry Replacement(int face, int moved, V3 position)
    {
        var triangle = reader.Face(face);
        return new TriangleGeometry(Position(triangle[0]), Position(triangle[1]), Position(triangle[2]));

        V3 Position(int vertex) => welded[vertex] == moved ? position : positions[welded[vertex]];
    }
}
