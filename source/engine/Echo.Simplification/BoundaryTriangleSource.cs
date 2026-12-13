using Echo.Geometry;
using Echo.Storage.Resources;

namespace Echo.Simplification;

// Snapshot only fixed boundary faces. Parallel queries avoid contending on the
// original mesh page cache while the shared memory budget still governs storage.
internal sealed class BoundaryTriangleSource : ITriangleGeometrySource, IDisposable
{
    private readonly WorkBuffers? scratch;
    private readonly IList<TriangleGeometry> triangles;

    public BoundaryTriangleSource(ITriangleGeometrySource source, IList<int> faces,
        CancellationToken cancellation, WorkBuffers? work)
    {
        scratch = work?.CreateScope(preferResident: true);
        triangles = scratch?.List(new CollisionTriangleCodec()) ?? new List<TriangleGeometry>();
        try
        {
            foreach (var face in faces)
            {
                cancellation.ThrowIfCancellationRequested();
                if (source.Read(face) is { } triangle)
                {
                    triangles.Add(triangle);
                }
            }
        }
        catch
        {
            scratch?.Dispose();
            throw;
        }
    }

    public int Count => triangles.Count;
    public TriangleGeometry? Read(int face) => triangles[face];

    public void Dispose() => scratch?.Dispose();
}
