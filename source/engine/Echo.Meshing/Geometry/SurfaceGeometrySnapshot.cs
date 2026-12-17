using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage;

namespace Echo.Meshing.Geometry;

// A shared, immutable view of the indexed geometry. Ray queries need neither
// page-cache locks nor per-triangle arrays. Existing vertices/faces must remain
// unchanged for the index's lifetime; newly filled faces use its additions list.
public sealed class SurfaceGeometrySnapshot : IDisposable
{
    private V3[] vertices = [];
    private SurfaceTriangleVertices[] faces = [];
    private readonly PageMemoryReservation? reservation;

    public SurfaceGeometrySnapshot(Surface mesh, CancellationToken cancellation)
    {
        Reader = new SurfaceGeometryReader(mesh);
        var pagedFaces = mesh.Faces as PagedList<int[]>;
        var pagedVertices = mesh.Vertices as PagedList<double[]>;
        if (pagedFaces == null && pagedVertices == null)
        {
            return;
        }

        var bytes = checked(mesh.Vertices.Count * 24L + mesh.Faces.Count * 12L + 128);
        reservation = pagedFaces != null ? pagedFaces.TryReserveMemory(bytes) : pagedVertices!.TryReserveMemory(bytes);
        if (reservation == null)
        {
            return;
        }

        try
        {
            cancellation.ThrowIfCancellationRequested();
            vertices = GC.AllocateUninitializedArray<V3>(mesh.Vertices.Count);
            faces = GC.AllocateUninitializedArray<SurfaceTriangleVertices>(mesh.Faces.Count);
            for (var start = 0; start < vertices.Length; start += 4096)
            {
                cancellation.ThrowIfCancellationRequested();
                Reader.ReadVertices(start, vertices.AsSpan(start, Math.Min(4096, vertices.Length - start)));
            }

            for (var start = 0; start < faces.Length; start += 4096)
            {
                cancellation.ThrowIfCancellationRequested();
                Reader.ReadFaces(start, faces.AsSpan(start, Math.Min(4096, faces.Length - start)));
            }

            Reader = new SurfaceGeometryReader(mesh, this);
        }
        catch
        {
            reservation.Dispose();
            throw;
        }
    }

    public SurfaceGeometryReader Reader
    {
        get;
    }
    internal ReadOnlySpan<V3> Vertices => vertices;
    internal ReadOnlySpan<SurfaceTriangleVertices> Faces => faces;
    internal bool IsAvailable => reservation != null;

    internal SurfaceTriangle Triangle(int index)
    {
        var face = faces[index];
        return new SurfaceTriangle(vertices[face.A], vertices[face.B], vertices[face.C]);
    }

    public void Dispose()
    {
        vertices = [];
        faces = [];
        reservation?.Dispose();
    }
}
