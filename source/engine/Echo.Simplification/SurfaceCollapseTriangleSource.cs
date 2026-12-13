using Echo.Geometry;
using Echo.Models;
using Echo.Storage;
using Echo.Storage.Pages;

namespace Echo.Simplification;

internal sealed class SurfaceCollapseTriangleSource : ITriangleGeometrySource
{
    private readonly Surface surface;
    private readonly PositionRecordCodec positions = new();
    private readonly FaceVerticesCodec faces = new();

    public SurfaceCollapseTriangleSource(Surface surface)
    {
        this.surface = surface;
    }

    public int Count => surface.Faces.Count;

    public TriangleGeometry? Read(int index)
    {
        FaceVertices face;
        if (surface.Faces is PagedList<int[]> paged)
        {
            Span<FaceVertices> record = stackalloc FaceVertices[1];
            paged.ReadRange(index, record, faces);
            face = record[0];
        }
        else if (surface.Faces is RecordListView<FaceVertices, int[]> view)
        {
            face = view.Records[index];
        }
        else
        {
            var indices = surface.Faces[index];
            face = new FaceVertices(indices[0], indices[1], indices[2]);
        }

        return new TriangleGeometry(SimplificationGeometry.Vertex(surface, face.A, positions),
            SimplificationGeometry.Vertex(surface, face.B, positions), SimplificationGeometry.Vertex(surface, face.C, positions));
    }
}
