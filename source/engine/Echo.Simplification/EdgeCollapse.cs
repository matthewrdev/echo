using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Simplification;

public sealed class EdgeCollapse : IEdgeCollapse
{
    private readonly Echo.Resources.IProcessingResourcePlanner? planner;

    public EdgeCollapse(Echo.Resources.IProcessingResourcePlanner? planner = null)
    {
        this.planner = planner;
    }

    /// <summary>Collapses edges toward a face budget while enforcing topology and configured detail tolerances.</summary>
    /// <remarks>Quadric error ranks candidates; constraints can prevent reaching the requested face count.</remarks>
    /// <seealso href="https://www.cs.cmu.edu/~garland/quadrics/quadrics.html">Garland and Heckbert (1997), quadric error metrics</seealso>
    public Surface Reduce(Surface sourceMesh, int targetFaceCount, CancellationToken cancellation, double detailTolerance = 0, IReadOnlyList<double>? vertexTolerances = null, WorkBuffers? work = null, Action<OperationProgress>? progress = null)
    {
        var regions = CollapsePartitions.RegionCount(sourceMesh.Faces.Count);
        if (regions >= 2)
        {
            return ParallelMeshCollapse.Reduce(this, sourceMesh, targetFaceCount, cancellation, detailTolerance,
                vertexTolerances, work, progress, regions, Echo.Resources.ResourceSizing.Processors(), resources: planner?.Current);
        }

        return ReduceCore(sourceMesh, targetFaceCount, cancellation, detailTolerance, vertexTolerances, work, progress);
    }

    public Surface ReduceWithLockedVertices(Surface sourceMesh, int targetFaceCount, IReadOnlyList<bool> lockedVertices,
        CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null,
        int maximumWorkers = 0)
    {
        if (lockedVertices.Count != sourceMesh.Vertices.Count)
        {
            throw new ArgumentException("Expected one boundary flag per vertex.", nameof(lockedVertices));
        }

        var regions = CollapsePartitions.RegionCount(sourceMesh.Faces.Count);
        if (maximumWorkers > 0 && regions >= 2)
        {
            return ParallelMeshCollapse.Reduce(this, sourceMesh, targetFaceCount, cancellation, 0, null,
                work, progress, regions, maximumWorkers, lockedVertices, planner?.Current);
        }

        return ReduceCore(sourceMesh, targetFaceCount, cancellation, work: work, progress: progress, lockedVertices: lockedVertices);
    }

    public Surface ReduceTextured(Surface sourceMesh, int targetFaceCount, IList<double[]> uvs,
        IReadOnlyList<bool> lockedVertices, IList<double[]> outputUvs, CancellationToken cancellation)
    {
        var outputVertices = new List<int>();
        var reduced = ReduceCore(sourceMesh, targetFaceCount, cancellation,
            lockedVertices: lockedVertices, output: new CollapseOutput { Vertices = outputVertices }, textureCoordinates: uvs);
        foreach (var vertex in outputVertices)
        {
            outputUvs.Add(uvs[vertex]);
        }

        return reduced;
    }

    internal Surface ReduceCore(Surface sourceMesh, int targetFaceCount, CancellationToken cancellation, double detailTolerance = 0,
        IReadOnlyList<double>? vertexTolerances = null, WorkBuffers? work = null, Action<OperationProgress>? progress = null,
        IReadOnlyList<bool>? lockedVertices = null, CollapseOutput output = default,
        IReadOnlyList<Vertex>? initialVertices = null,
        IList<double[]>? textureCoordinates = null, CollapseRegionConstraint? regionConstraint = null,
        IReadOnlyList<bool>? inputUnchangedFaces = null, bool captureOnly = false,
        RecoveryValidation? validation = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!double.IsFinite(detailTolerance) || detailTolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(detailTolerance));
        }

        if (vertexTolerances != null)
        {
            if (vertexTolerances.Count != sourceMesh.Vertices.Count)
            {
                throw new ArgumentException("Expected a finite nonnegative tolerance per source vertex.", nameof(vertexTolerances));
            }

            for (var index = 0; index < vertexTolerances.Count; index++)
            {
                var value = vertexTolerances[index];
                if (!double.IsFinite(value) || value < 0)
                {
                    throw new ArgumentException("Expected a finite nonnegative tolerance per source vertex.", nameof(vertexTolerances));
                }
            }
        }

        // For textured reductions the surviving endpoint keeps its original UV.
        // Lock chart and tile borders in the caller, and reject UV flips below.
        using var textureVertices = textureCoordinates == null ? null : new PooledBuffer<int>(sourceMesh.Vertices.Count);
        if (textureVertices != null)
        {
            for (var index = 0; index < textureVertices.Count; index++)
            {
                textureVertices[index] = index;
            }
        }

        var outputWork = work;
        using var scratch = work?.CreateScope(preferResident: true);
        work = scratch;
        IList<double>? tolerances = null;
        var movableVertices = 0;
        if (vertexTolerances != null)
        {
            tolerances = work?.List(new DoubleRecordCodec()) ?? new List<double>(vertexTolerances.Count);
            foreach (var tolerance in vertexTolerances)
            {
                tolerances.Add(tolerance);
                if (tolerance > 0)
                {
                    movableVertices++;
                }
            }
        }

        var needsCompaction = output.RequiresCompaction || validation != null;
        var hasReductionWork = sourceMesh.Faces.Count > targetFaceCount || detailTolerance > 0 || tolerances != null;
        if (!hasReductionWork && !needsCompaction)
        {
            return sourceMesh;
        }

        var updates = new SimplificationProgress(progress);
        using var removedBuffer = work == null ? new PooledBuffer<bool>(sourceMesh.Faces.Count) : null;
        var topology = new CollapseTopology(sourceMesh, initialVertices, work, removedBuffer, updates, cancellation);
        var remaining = topology.Faces.Count;

        // A zero tolerance permanently fixes an endpoint. The queue can still
        // grow beyond this bucket estimate without dropping eligible edges.
        var estimatedEdges = tolerances == null ? topology.Faces.Count : (int)Math.Min(topology.Faces.Count, 3L * movableVertices);
        using var queue = new CollapseCandidateQueue(estimatedEdges, work, cancellation);
        var candidates = new CollapseCandidates(topology, queue, lockedVertices, tolerances, detailTolerance, textureVertices != null);
        using var edgeScratch = work?.CreateScope();
        var edges = topology.IndexEdges(initialVertices != null, captureOnly, tolerances, lockedVertices, estimatedEdges,
            edgeScratch, updates, cancellation, out var completeIncidence);
        if (captureOnly)
        {
            // Restored regions need the same face and boundary quadrics as
            // reduced regions, but no queue ranking or collision tree.
            ArgumentNullException.ThrowIfNull(output.States);
            foreach (var vertex in topology.Vertices)
            {
                cancellation.ThrowIfCancellationRequested();
                output.States.Add(vertex);
            }

            return sourceMesh;
        }

        updates.Start(SimplificationPhase.Candidates, edges.Count, "edges");
        var rankedEdges = 0;
        // Region jobs already run in parallel. For independent, unconstrained
        // meshes all initial candidates are live and boundary reads are immutable.
        var unconstrained = lockedVertices == null && tolerances == null && regionConstraint == null;
        var rankAll = completeIncidence && unconstrained && remaining > targetFaceCount;
        var ranked = rankAll && InitialCandidateRanking.TryRank(edges, queue, updates, work, planner?.Current,
            candidates.Rank, cancellation);
        if (!ranked)
        {
            foreach (var edge in edges.Edges())
            {
                cancellation.ThrowIfCancellationRequested();
                // InitialEdgeIndex emits each undirected edge exactly once.
                candidates.Offer(edge.A, edge.B, remaining <= targetFaceCount, knownAbsent: true);
                updates.Advance(++rankedEdges);
            }
        }

        updates.Complete();
        edgeScratch?.Dispose();
        updates.Start(SimplificationPhase.Collisions, topology.Faces.Count, "triangles");
        var sparseEdits = topology.Faces.Count >= 65536 && queue.Count <= topology.Faces.Count / 32;
        using var collisions = queue.Count == 0 ? null : new CollapseCollisionGuard(topology.Vertices, topology.Faces, topology.Removed, cancellation, work,
            progress == null ? null : indexed => updates.Advance(indexed), regionConstraint, sparseEdits);
        var collisionRebuildAt = remaining / 2;
        updates.Complete();
        updates.Start(SimplificationPhase.Collapse, null, "candidates");

        using var fan = new CollapseFan(topology, stackalloc int[2], stackalloc int[24], stackalloc PreparedTriangle[16]);
        // Initial ranking offered every edge. An unchanged edge can need
        // another offer only if it came off the heap and failed validation.
        using var retryBuffer = work == null ? new PooledBuffer<bool>(topology.Vertices.Count) : null;
        IList<bool> mayRetry = work?.Filled(topology.Vertices.Count, false, new BoolRecordCodec(), cancellation) ?? retryBuffer!;
        // A face ceiling alone leaves uniformly tessellated meshes untouched.
        // Continue below it while RMS distance to the accumulated source planes
        // is small. Normalizing by plane count keeps the tolerance in distance
        // units instead of growing with the number of contributing planes.
        var evaluated = 0L;
        var targetOnly = detailTolerance == 0 && tolerances == null;
        // Offer already applies the tolerance when the initial count fits.
        // Only a transition from budget reduction needs to prune the heap.
        var filteredForTolerance = remaining <= targetFaceCount;

        while (collisions != null && (!targetOnly || remaining > targetFaceCount))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!filteredForTolerance && remaining <= targetFaceCount)
            {
                // Discard the ineligible tail in one linear pass instead of
                // performing a heap removal for every rejected edge.
                queue.Retain(candidate => candidates.Current(candidate) && candidates.WithinTolerance(candidate.A, candidate.B, candidate.Error), cancellation);
                filteredForTolerance = true;
            }

            if (!queue.TryDequeue(out var edge))
            {
                break;
            }

            updates.Advance(++evaluated, remaining, queue.Count);
            if (!candidates.Current(edge))
            {
                continue;
            }

            mayRetry[edge.A] = true;
            mayRetry[edge.B] = true;

            if (regionConstraint is { } constraint && !constraint.Contains(edge.Position))
            {
                continue;
            }

            if (remaining <= targetFaceCount && !candidates.WithinTolerance(edge.A, edge.B, edge.Error))
            {
                continue;
            }

            var a = topology.Vertices[edge.A];
            var b = topology.Vertices[edge.B];

            if (!fan.TryCollect(a.Id, b.Id) || !fan.Allows(edge, b, textureCoordinates, textureVertices, collisions))
            {
                continue;
            }

            remaining -= fan.Apply(edge, ref a, ref b, textureVertices, tolerances);

            // Near the end of a pass, keep refitting the live index rather
            // than rebuilding millions of faces for a sparse residual queue.
            // Reconsider on every commit in case local repricing grows it.
            var rebuildDue = remaining > 0 && remaining <= collisionRebuildAt;
            if (rebuildDue && queue.Count > remaining / 16)
            {
                collisions.Rebuild(cancellation);
                collisionRebuildAt = remaining / 2;
            }
            else
            {
                collisions.Commit();
            }

            candidates.Refresh(edge, fan, mayRetry, remaining <= targetFaceCount);
        }

        updates.Complete(remaining);
        if (validation != null)
        {
            progress?.Invoke(new OperationProgress("Verify mesh regions", "Validating all edited faces after regional recovery…"));
            // An empty initial queue means no face was edited here. Validate
            // the joined input directly in that case, before compacting IDs.
            validation.Intersects = collisions == null
                ? RegionCollisionValidation.HasEditedIntersections(sourceMesh, validation.Unchanged, cancellation, work, validation.Workers)
                : collisions.HasEditedIntersections(new SurfaceCollapseTriangleSource(sourceMesh), validation, cancellation);
            if (validation.Intersects)
            {
                return sourceMesh;
            }
        }

        return output.Compact(sourceMesh, topology, work, outputWork, textureVertices, tolerances,
            inputUnchangedFaces, updates, cancellation);
    }
}
