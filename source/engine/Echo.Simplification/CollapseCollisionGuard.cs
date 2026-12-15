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

    public CollapseCollisionGuard(IList<Vertex> vertices, IList<FaceVertices> faces, IList<bool> removed,
        CancellationToken cancellation, WorkBuffers? work, Action<int>? progress, CollapseRegionConstraint? regionConstraint, bool sparseEdits)
    {
        source = new CollapseTriangleSource(vertices, faces, removed);
        this.work = work;
        index = new MutableTriangleIndex(source, cancellation, work, progress, sparseEdits);
        this.regionConstraint = regionConstraint;
    }

    public bool Allows(ReadOnlySpan<PreparedTriangle> proposed, ReadOnlySpan<int> changed)
    {
        for (var index = 0; index < proposed.Length; index++)
        {
            ref readonly var triangle = ref proposed[index];
            var crossesBoundary = regionConstraint is { } constraint && constraint.MayTouchBoundary(triangle.Geometry)
                && constraint.Boundary.Intersects(triangle.Geometry, boundaryExclusions);
            if (crossesBoundary)
            {
                return false;
            }

            foreach (ref readonly var other in proposed[..index])
            {
                if (TriangleGeometryIntersection.Intersects(triangle, other))
                {
                    return false;
                }
            }
        }

        affected.Clear();
        foreach (var face in changed)
        {
            affected.Add(face);
        }

        return !index.IntersectsAny(proposed, affected);
    }

    public void Commit() => index.Update(affected);

    public void Rebuild(CancellationToken cancellation)
    {
        // Refitted bounds become loose as most of their original faces vanish.
        // Repartition surviving geometry without changing collision decisions.
        index.Dispose();
        index = new MutableTriangleIndex(source, cancellation, work);
    }

    // No more edits are permitted during this pass. Slots still correspond to
    // original faces, so the refitted tree and preservation flags agree.
    public bool HasEditedIntersections(SurfaceCollapseTriangleSource original, RecoveryValidation validation,
        CancellationToken cancellation)
    {
        return RegionCollisionValidation.AnyIntersection(source.Count, validation.Workers, cancellation, face =>
        {
            if (source.Read(face) is not { } current)
            {
                return false;
            }

            var unchanged = validation.Unchanged[face] && current == original.Read(face);
            return !unchanged && index.IntersectsFace(face);
        });
    }

    public void Dispose() => index.Dispose();
}
