using Echo.Geometry;
using Echo.Models;

namespace Echo.Meshing.Geometry;

// Extraction reads new vertices immediately to establish winding. Pending values
// remain readable until a bounded batch is committed in its original order.
internal sealed class BufferedSurfaceGeometryWriter
{
    private readonly SurfaceGeometryWriter writer;
    private readonly SurfaceGeometryReader reader;
    private readonly V3[] vertices = new V3[1024];
    private readonly SurfaceTriangleVertices[] faces = new SurfaceTriangleVertices[2048];
    private int committed;
    private int vertexCount;
    private int faceCount;

    public BufferedSurfaceGeometryWriter(Surface surface)
    {
        committed = surface.Vertices.Count;
        writer = new SurfaceGeometryWriter(surface);
        reader = new SurfaceGeometryReader(surface);
    }

    public int VertexCount => committed + vertexCount;

    public int AddVertex(V3 point)
    {
        var index = VertexCount;
        vertices[vertexCount++] = point;
        if (vertexCount == vertices.Length)
        {
            FlushVertices();
        }

        return index;
    }

    public V3 Vertex(int index) => index >= committed
        ? vertices[index - committed] : reader.Vertex(index);

    public void AddFace(SurfaceTriangleVertices face)
    {
        faces[faceCount++] = face;
        if (faceCount == faces.Length)
        {
            Flush();
        }
    }

    public void Flush()
    {
        FlushVertices();
        writer.AddFaces(faces.AsSpan(0, faceCount));
        faceCount = 0;
    }

    private void FlushVertices()
    {
        writer.AddVertices(vertices.AsSpan(0, vertexCount));
        committed += vertexCount;
        vertexCount = 0;
    }
}
