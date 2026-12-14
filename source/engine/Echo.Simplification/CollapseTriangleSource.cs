using Echo.Geometry;

namespace Echo.Simplification;

internal sealed class CollapseTriangleSource : ITriangleGeometrySource
{
    private readonly IList<Vertex> vertices;
    private readonly IList<FaceVertices> faces;
    private readonly IList<bool> removed;

    public CollapseTriangleSource(IList<Vertex> vertices, IList<FaceVertices> faces, IList<bool> removed)
    {
        this.vertices = vertices;
        this.faces = faces;
        this.removed = removed;
    }

    public int Count => faces.Count;

    public TriangleGeometry? Read(int face)
    {
        if (removed[face])
        {
            return null;
        }

        var triangle = faces[face];
        return new TriangleGeometry(vertices[triangle.A].Position, vertices[triangle.B].Position, vertices[triangle.C].Position);
    }
}
