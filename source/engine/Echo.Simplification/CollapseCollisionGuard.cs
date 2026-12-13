using System.Runtime.InteropServices;
using Echo.Geometry;
using Echo.Storage.Resources;

namespace Echo.Simplification;

internal sealed class CollapseCollisionGuard : IDisposable
{
    private readonly CollapseTriangleSource source;
    private MutableTriangleIndex index;
    private readonly WorkBuffers? work;
    private readonly CollapseRegionConstraint? regionConstraint;
    private readonly HashSet<int> boundaryExclusions = [];
    private readonly HashSet<int> affected = [];
    private readonly List<TriangleGeometry> proposed = [];

    public CollapseCollisionGuard(IList<Vertex> vertices, IList<FaceVertices> faces, IList<bool> removed,
        CancellationToken cancellation, WorkBuffers? work, Action<int>? progress, CollapseRegionConstraint? regionConstraint, bool sparseEdits)
    {
        source = new CollapseTriangleSource(vertices, faces, removed);
        this.work = work;
        index = new MutableTriangleIndex(source, cancellation, work, progress, sparseEdits);
        this.regionConstraint = regionConstraint;
    }

    public bool Allows(int first, int second, V3 position, ReadOnlySpan<int> changed, ReadOnlySpan<int> deleted)
    {
        affected.Clear();
        proposed.Clear();
        foreach (var face in changed)
        {
            affected.Add(face);
            if (deleted.Contains(face))
            {
                continue;
            }

            var triangle = source.Replacement(face, first, second, position);
            var crossesBoundary = regionConstraint is { } constraint && constraint.MayTouchBoundary(triangle)
                && constraint.Boundary.Intersects(triangle, boundaryExclusions);
            if (crossesBoundary)
            {
                return false;
            }

            foreach (var other in proposed)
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

    public void Rebuild(CancellationToken cancellation)
    {
        // Refitted bounds become loose as most of their original faces vanish.
        // Repartition surviving geometry without changing collision decisions.
        index.Dispose();
        index = new MutableTriangleIndex(source, cancellation, work);
    }

    public void Dispose() => index.Dispose();
}
