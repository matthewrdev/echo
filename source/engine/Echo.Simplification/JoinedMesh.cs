using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Simplification;

internal sealed class JoinedMesh
{
    public Surface Surface
    {
        get;
    }
    public IReadOnlyList<Vertex> States
    {
        get;
    }
    public IReadOnlyList<double>? Tolerances
    {
        get;
    }
    public IReadOnlyList<bool>? Locked
    {
        get;
    }
    public IReadOnlyList<bool> Unchanged
    {
        get;
    }
    public bool Intersects
    {
        get;
    }

    public JoinedMesh(IReadOnlyList<CollapseRegion> regions, int vertexCount, bool hasTolerances,
        IReadOnlyList<bool>? lockedVertices, WorkBuffers? scratch, CancellationToken cancellation,
        Action<OperationProgress>? progress, Span<bool> conflicts, SeamConflicts[]? seams = null, bool inherited = false)
    {
        var regionCount = regions.Count;
        progress?.Invoke(new OperationProgress("Join mesh regions", "Joining fixed shared boundaries by original vertex identity…", 0, regionCount, "regions"));
        var positionCodec = new PositionRecordCodec();
        // Verification repeatedly reads individual corners. Keep typed
        // records until the result is copied to the caller.
        Surface = SimplificationGeometry.ValidationSurface(scratch, out var joinedPositions, out var joinedFaces);
        IList<Vertex> joinedStates = scratch?.List(new VertexRecordCodec()) ?? new List<Vertex>();
        IList<bool> unchangedFaces = scratch?.List(new BoolRecordCodec()) ?? new List<bool>();
        using var remapBuffer = scratch == null ? new PooledBuffer<int>(vertexCount, -1) : null;
        IList<int> remap = scratch?.Filled(vertexCount, -1, new IntRecordCodec(), cancellation)
            ?? remapBuffer!;
        IList<double>? joinedTolerances = !hasTolerances ? null : scratch?.List(new DoubleRecordCodec()) ?? new List<double>();
        IList<bool>? joinedLocked = lockedVertices == null ? null : scratch?.List(new BoolRecordCodec()) ?? new List<bool>();
        using var regionBounds = new PooledBuffer<CollapseRegionBounds>(regionCount);
        for (var regionIndex = 0; regionIndex < regionCount; regionIndex++)
        {
            var region = regions[regionIndex];
            var reduced = region.Reduced!;
            using var mapScope = scratch?.CreateScope();
            using var buffer = mapScope == null ? new PooledBuffer<int>(reduced.Vertices.Count) : null;
            IList<int> localMap = mapScope?.Filled(reduced.Vertices.Count, 0, new IntRecordCodec(), cancellation) ?? buffer!;
            var firstFace = Surface.Faces.Count;
            var low = new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            var high = low * -1;
            for (var index = 0; index < reduced.Vertices.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var position = SimplificationGeometry.Vertex(reduced, index, positionCodec);
                low = new V3(Math.Min(low.X, position.X), Math.Min(low.Y, position.Y), Math.Min(low.Z, position.Z));
                high = new V3(Math.Max(high.X, position.X), Math.Max(high.Y, position.Y), Math.Max(high.Z, position.Z));
                var original = region.OriginalVertices[region.OutputVertices[index]];
                var mapped = remap[original];
                if (mapped < 0)
                {
                    mapped = Surface.Vertices.Count;
                    remap[original] = mapped;
                    joinedPositions.Add(position);
                    joinedStates.Add(region.OutputStates[index]);
                    joinedTolerances?.Add(region.OutputTolerances![index]);
                    joinedLocked?.Add(lockedVertices![original]);
                }
                else if (!inherited)
                {
                    // Only the first partition contributes partial quadrics.
                    // Later partitions already share the complete error metric.
                    var state = joinedStates[mapped];
                    var contribution = region.OutputStates[index];
                    state.PlaneCount += contribution.PlaneCount;
                    for (var row = 0; row < 4; row++)
                    {
                        for (var column = row; column < 4; column++)
                        {
                            state[row * 4 + column] += contribution[row * 4 + column];
                        }
                    }

                    joinedStates[mapped] = state;
                }

                localMap[index] = mapped;
            }

            var regionFace = 0;
            foreach (var face in SimplificationGeometry.Faces(reduced))
            {
                cancellation.ThrowIfCancellationRequested();
                unchangedFaces.Add(region.UnchangedFaces[regionFace++]);
                joinedFaces.Add(new FaceVertices(localMap[face.A], localMap[face.B], localMap[face.C]));
            }

            regionBounds[regionIndex] = new CollapseRegionBounds(firstFace, Surface.Faces.Count - firstFace, low, high);
        }

        (remap as IDisposable)?.Dispose();
        States = (IReadOnlyList<Vertex>)joinedStates;
        Tolerances = (IReadOnlyList<double>?)joinedTolerances;
        Locked = (IReadOnlyList<bool>?)joinedLocked;
        Unchanged = (IReadOnlyList<bool>)unchangedFaces;
        progress?.Invoke(new OperationProgress("Verify mesh regions", "Checking joined regions for crossing surfaces…"));
        Intersects = RegionCollisionValidation.HasIntersections(Surface, regionBounds, cancellation, scratch, progress,
            Unchanged, conflicts, seams);
    }
}
