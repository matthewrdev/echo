using System.Runtime.InteropServices;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

internal sealed class RefitCollisionGuard : IDisposable
{
    private readonly RefitTriangleSource source;
    private readonly MutableTriangleIndex index;
    private readonly HashSet<int> affected = [];
    private readonly List<PreparedTriangle> proposed = [];

    public RefitCollisionGuard(Surface surface, IList<int> welded, IList<V3> positions,
        CancellationToken cancellation, WorkBuffers? work)
    {
        source = new RefitTriangleSource(surface, welded, positions);
        index = new MutableTriangleIndex(source, cancellation, work);
    }

    public bool Allows(int vertex, V3 position, int first, IList<int> links)
    {
        affected.Clear();
        for (var slot = first; slot >= 0; slot = links[slot])
        {
            affected.Add(slot / 3);
        }

        proposed.Clear();
        foreach (var face in affected)
        {
            var triangle = new PreparedTriangle(source.Replacement(face, vertex, position));
            foreach (ref readonly var other in CollectionsMarshal.AsSpan(proposed))
            {
                if (TriangleGeometryIntersection.Intersects(triangle, other))
                {
                    return false;
                }
            }

            proposed.Add(triangle);
        }

        return !index.IntersectsAny(CollectionsMarshal.AsSpan(proposed), affected);
    }

    public void Commit() => index.Update(affected);

    public void Dispose() => index.Dispose();
}
