using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing;

/// <summary>Shared nearest-triangle queries while the observed mesh remains immutable.</summary>
public sealed class ObservedSurfaceIndex : IDisposable
{
    internal SurfaceTriangleIndex Index
    {
        get;
    }
    internal int FaceCount
    {
        get;
    }

    public ObservedSurfaceIndex(Surface observed, CancellationToken cancellation, WorkBuffers? work = null)
    {
        cancellation.ThrowIfCancellationRequested();
        FaceCount = observed.Faces.Count;
        Index = new SurfaceTriangleIndex(observed, cancellation, work);
    }

    public void Dispose() => Index.Dispose();
}
