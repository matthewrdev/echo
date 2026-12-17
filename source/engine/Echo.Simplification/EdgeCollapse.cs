using System.Runtime.InteropServices;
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
            lockedVertices: lockedVertices, outputVertices: outputVertices, textureCoordinates: uvs);
        foreach (var vertex in outputVertices)
        {
            outputUvs.Add(uvs[vertex]);
        }

        return reduced;
    }

    internal Surface ReduceCore(Surface sourceMesh, int targetFaceCount, CancellationToken cancellation, double detailTolerance = 0,
        IReadOnlyList<double>? vertexTolerances = null, WorkBuffers? work = null, Action<OperationProgress>? progress = null,
        IReadOnlyList<bool>? lockedVertices = null, IList<int>? outputVertices = null, IList<double>? outputTolerances = null,
        IReadOnlyList<Vertex>? initialVertices = null, IList<Vertex>? outputStates = null,
        IList<double[]>? textureCoordinates = null, CollapseRegionConstraint? regionConstraint = null,
        IList<bool>? outputUnchangedFaces = null, IReadOnlyList<bool>? inputUnchangedFaces = null, bool captureOnly = false,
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

        var needsCompaction = outputVertices != null || outputUnchangedFaces != null;
        var hasReductionWork = sourceMesh.Faces.Count > targetFaceCount || detailTolerance > 0 || tolerances != null;
        if (!hasReductionWork && !needsCompaction)
        {
            return sourceMesh;
        }

        var updates = new SimplificationProgress(progress);
        var adjacencyRecords = work == null ? 0 : sourceMesh.Vertices.Count;
        updates.Start(SimplificationPhase.Vertices, sourceMesh.Vertices.Count + (long)adjacencyRecords, "records");
        var adjacency = new VertexFacesStore(sourceMesh.Vertices.Count, work, cancellation, count => updates.Advance(work == null ? 0 : count));
        IList<Vertex> vertices = work?.List(new VertexRecordCodec()) ?? new List<Vertex>(sourceMesh.Vertices.Count);
        IList<int> revisions = work?.List(new IntRecordCodec()) ?? new List<int>(sourceMesh.Vertices.Count);
        IList<BoundaryState> boundaries = work?.List(new BoundaryStateRecordCodec()) ?? new List<BoundaryState>(sourceMesh.Vertices.Count);
        var vertexIndex = 0;
        foreach (var position in SimplificationGeometry.Vertices(sourceMesh))
        {
            cancellation.ThrowIfCancellationRequested();
            var index = vertexIndex++;
            var vertex = initialVertices == null
                ? new Vertex { Id = index, Position = position }
                : initialVertices[index] with
                {
                    Id = index,
                    Revision = 0,
                    Removed = false
                };
            vertices.Add(vertex);
            revisions.Add(0);
            boundaries.Add(BoundaryState.Unknown);
            updates.Advance(adjacencyRecords + (long)index + 1);
        }

        updates.Complete();
        updates.Start(SimplificationPhase.Triangles, sourceMesh.Faces.Count, "triangles");
        IList<FaceVertices> faces = work?.List(new FaceVerticesCodec()) ?? new List<FaceVertices>(sourceMesh.Faces.Count);
        using var removedBuffer = work == null ? new PooledBuffer<bool>(sourceMesh.Faces.Count) : null;
        IList<bool> removed = work?.List(new BoolRecordCodec()) ?? removedBuffer!;
        foreach (var face in SimplificationGeometry.Faces(sourceMesh))
        {
            cancellation.ThrowIfCancellationRequested();
            faces.Add(face);
            if (work != null)
            {
                removed.Add(false);
            }

            updates.Advance(faces.Count);
        }

        updates.Complete();
        updates.Start(SimplificationPhase.Quadrics, faces.Count, "triangles");
        adjacency.Initialize(faces, cancellation);
        var remaining = faces.Count;
        var planeFaces = initialVertices == null ? faces.Count : 0;
        for (var i = 0; i < planeFaces; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            updates.Advance(i);
            var f = faces[i];

            var a = vertices[f[0]].Position;
            var normal = (vertices[f[1]].Position - a).Cross(vertices[f[2]].Position - a).Unit;
            var contribution = new Quadric(normal, a, 1);
            for (var corner = 0; corner < 3; corner++)
            {
                var v = f[corner];
                var vertex = vertices[v];
                vertex.PlaneCount++;
                vertex.Accumulate(contribution);
                vertices[v] = vertex;
            }
        }

        updates.Complete();
        // A zero tolerance permanently fixes an endpoint. The queue can still
        // grow beyond this bucket estimate without dropping eligible edges.
        var estimatedEdges = tolerances == null ? faces.Count : (int)Math.Min(faces.Count, 3L * movableVertices);
        using var queue = new CollapseCandidateQueue(estimatedEdges, work, cancellation);
        var edgeCounts = new Dictionary<int, int>();
        var boundaryNeighbours = new LocalSet<int>();
        void Neighbours(int vertex, LocalSet<int> result)
        {
            result.Clear();
            var measureBoundary = boundaries[vertex] == BoundaryState.Unknown;
            if (measureBoundary)
            {
                edgeCounts.Clear();
            }

            foreach (var face in adjacency.Faces(vertex))
            {
                var triangleVertices = faces[face];
                for (var corner = 0; corner < 3; corner++)
                {
                    var neighbour = triangleVertices[corner];
                    if (neighbour != vertex)
                    {
                        result.Add(neighbour);
                        if (measureBoundary)
                        {
                            CollectionsMarshal.GetValueRefOrAddDefault(edgeCounts, neighbour, out _)++;
                        }
                    }
                }
            }

            if (measureBoundary)
            {
                var hasBoundary = false;
                foreach (var edgeCount in edgeCounts.Values)
                {
                    if (edgeCount == 1)
                    {
                        hasBoundary = true;
                        break;
                    }
                }

                boundaries[vertex] = hasBoundary ? BoundaryState.Boundary : BoundaryState.Interior;
            }
        }
        bool Boundary(int vertex)
        {
            var cached = boundaries[vertex];
            if (cached != BoundaryState.Unknown)
            {
                return cached == BoundaryState.Boundary;
            }

            Neighbours(vertex, boundaryNeighbours);
            return boundaries[vertex] == BoundaryState.Boundary;
        }
        void Offer(int a, int b, bool knownAbsent = false)
        {
            if (a == b)
            {
                return;
            }

            if (lockedVertices != null && (lockedVertices[a] || lockedVertices[b]))
            {
                return;
            }

            if (a > b)
            {
                var t = a;
                a = b;
                b = t;
            }

            if (tolerances != null && (tolerances[a] == 0 || tolerances[b] == 0))
            {
                return;
            }

            var va = vertices[a];
            var vb = vertices[b];
            if (va.Removed || vb.Removed)
            {
                return;
            }

            var rank = Rank(a, b, va, vb);
            if (remaining <= targetFaceCount && !WithinTolerance(a, b, rank.Candidate.Error))
            {
                if (!knownAbsent)
                {
                    queue.Remove(a, b);
                }

                return;
            }

            queue.Offer(rank.Candidate, rank.Priority, knownAbsent);
        }

        RankedEdge Rank(int a, int b, in Vertex va, in Vertex vb)
        {
            var aBoundary = Boundary(a);
            var bBoundary = Boundary(b);
            Span<V3> options = stackalloc V3[3];
            var optionCount = 1;
            if (aBoundary && !bBoundary)
            {
                options[0] = va.Position;
            }
            else if (bBoundary && !aBoundary)
            {
                options[0] = vb.Position;
            }
            else
            {
                options[0] = va.Position;
                options[1] = vb.Position;
                options[2] = (va.Position + vb.Position) * .5;
                optionCount = textureVertices == null ? 3 : 2;
            }

            var best = double.PositiveInfinity;
            var bestPoint = options[0];
            var quadric = new EdgeQuadric(va, vb);
            Span<double> errors = stackalloc double[3];
            quadric.Evaluate(options[..optionCount], errors);
            for (var optionIndex = 0; optionIndex < optionCount; optionIndex++)
            {
                var option = options[optionIndex];
                var error = errors[optionIndex];
                error = Math.Max(0, error) / (va.PlaneCount + vb.PlaneCount);
                if (error < best)
                {
                    best = error;
                    bestPoint = option;
                }
            }

            var priority = best + (va.Position - vb.Position).Length * 1e-8;
            return new RankedEdge(new Candidate(a, b, revisions[a], revisions[b], bestPoint, best), priority);
        }

        bool WithinTolerance(int a, int b, double error)
        {
            var tolerance = tolerances == null ? detailTolerance : Math.Min(tolerances[a], tolerances[b]);
            return tolerance > 0 && error <= tolerance * tolerance;
        }

        updates.Start(SimplificationPhase.Edges, faces.Count, "triangles");
        var indexedFaces = 0;
        // With distinct corners every incident face contributes exactly once
        // to an undirected edge. Joined regions may omit fixed edges entirely.
        var completeIncidence = initialVertices == null && !captureOnly;
        using var edgeScratch = work?.CreateScope();
        // Joined regions carry the original plane and boundary constraints.
        // Only this pass can omit fixed edges from the candidate index.
        var joinedTolerances = initialVertices == null ? null : tolerances;
        var edgeCapacity = joinedTolerances == null ? faces.Count : estimatedEdges;
        var edges = new InitialEdgeIndex(edgeCapacity, edgeScratch, cancellation);
        foreach (var f in faces)
        {
            cancellation.ThrowIfCancellationRequested();
            var faceIndex = indexedFaces++;
            var repeatedCorner = f.A == f.B || f.B == f.C || f.C == f.A;
            completeIncidence &= !repeatedCorner;
            updates.Advance(faceIndex);
            for (var i = 0; i < 3; i++)
            {
                var a = f[i];
                var b = f[(i + 1) % 3];
                if (joinedTolerances != null && (joinedTolerances[a] == 0 || joinedTolerances[b] == 0))
                {
                    continue;
                }

                edges.Add(a, b, initialVertices == null ? faceIndex : -1);
            }
        }

        updates.Complete();
        updates.Start(SimplificationPhase.Boundaries, edges.Count, "edges");
        var constrainedEdges = 0;
        if (completeIncidence)
        {
            for (var i = 0; i < boundaries.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (Movable(i))
                {
                    boundaries[i] = BoundaryState.Interior;
                }
            }
        }

        bool Movable(int index) =>
            (lockedVertices == null || !lockedVertices[index]) && (tolerances == null || tolerances[index] != 0);

        // Constrain open boundaries in their own perpendicular planes. On a flat
        // patch, face quadrics alone have zero cost for cutting away its corners.
        var boundaryEdges = initialVertices == null ? edges.Records : Array.Empty<InitialEdgeRecord>();
        foreach (var edge in boundaryEdges)
        {
            cancellation.ThrowIfCancellationRequested();
            updates.Advance(constrainedEdges++);

            // For a self-edge the original incident-face test counts every
            // face containing that vertex, even if it has no repeated corner.
            var sharedFace = edge.SoleFace;
            if (sharedFace < 0 || (edge.A == edge.B && adjacency.Count(edge.A) != 1))
            {
                continue;
            }

            var vertexA = vertices[edge.A];
            var vertexB = vertices[edge.B];
            var f = faces[sharedFace];
            var a = vertexA.Position;
            var b = vertexB.Position;
            var origin = vertices[f[0]].Position;
            var faceNormal = (vertices[f[1]].Position - origin).Cross(vertices[f[2]].Position - origin).Unit;
            var normal = (b - a).Cross(faceNormal).Unit;
            var contribution = new Quadric(normal, a, 100);
            for (var endpoint = 0; endpoint < 2; endpoint++)
            {
                var vi = endpoint == 0 ? edge.A : edge.B;
                if (completeIncidence && boundaries[vi] != BoundaryState.Unknown)
                {
                    boundaries[vi] = BoundaryState.Boundary;
                }

                var vertex = endpoint == 0 ? vertexA : vertexB;
                vertex.Accumulate(contribution);
                vertices[vi] = vertex;
            }
        }

        updates.Complete();
        if (captureOnly)
        {
            // Restored regions need the same face and boundary quadrics as
            // reduced regions, but no queue ranking or collision tree.
            ArgumentNullException.ThrowIfNull(outputStates);
            foreach (var vertex in vertices)
            {
                cancellation.ThrowIfCancellationRequested();
                outputStates.Add(vertex);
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
            edge => Rank(edge.A, edge.B, vertices[edge.A], vertices[edge.B]), cancellation);
        if (!ranked)
        {
            foreach (var edge in edges.Edges())
            {
                cancellation.ThrowIfCancellationRequested();
                // InitialEdgeIndex emits each undirected edge exactly once.
                Offer(edge.A, edge.B, knownAbsent: true);
                updates.Advance(++rankedEdges);
            }
        }

        updates.Complete();
        edgeScratch?.Dispose();
        updates.Start(SimplificationPhase.Collisions, faces.Count, "triangles");
        var sparseEdits = faces.Count >= 65536 && queue.Count <= faces.Count / 32;
        using var collisions = queue.Count == 0 ? null : new CollapseCollisionGuard(vertices, faces, removed, cancellation, work,
            progress == null ? null : indexed => updates.Advance(indexed), regionConstraint, sparseEdits);
        var collisionRebuildAt = remaining / 2;
        updates.Complete();
        updates.Start(SimplificationPhase.Collapse, null, "candidates");

        Span<int> shared = stackalloc int[2];
        using var proposed = new FanBuffer<PreparedTriangle>(stackalloc PreparedTriangle[16]);
        var neighboursA = new LocalSet<int>();
        var neighboursB = new LocalSet<int>();
        using var affected = new FanBuffer<int>(stackalloc int[24]);
        var touched = new LocalSet<int>();
        var updatedNeighbours = new LocalSet<int>();
        var oppositeEdges = new LocalSet<long>();
        var costChanged = new LocalSet<int>();
        var neighbourhoods = new List<CollapseNeighbourhood>();
        // Initial ranking offered every edge. An unchanged edge can need
        // another offer only if it came off the heap and failed validation.
        using var retryBuffer = work == null ? new PooledBuffer<bool>(vertices.Count) : null;
        IList<bool> mayRetry = work?.Filled(vertices.Count, false, new BoolRecordCodec(), cancellation) ?? retryBuffer!;
        // A face ceiling alone leaves uniformly tessellated meshes untouched.
        // Continue below it while RMS distance to the accumulated source planes
        // is small. Normalizing by plane count keeps the tolerance in distance
        // units instead of growing with the number of contributing planes.
        var evaluated = 0L;
        var targetOnly = detailTolerance == 0 && tolerances == null;
        // Offer already applies the tolerance when the initial count fits.
        // Only a transition from budget reduction needs to prune the heap.
        var filteredForTolerance = remaining <= targetFaceCount;
        bool Current(Candidate candidate)
        {
            // Check compact revision stamps before decoding full vertices.
            // Candidates rejected by Offer still need this topology guard.
            return revisions[candidate.A] == candidate.RevisionA && revisions[candidate.B] == candidate.RevisionB;
        }
        while (collisions != null && (!targetOnly || remaining > targetFaceCount))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!filteredForTolerance && remaining <= targetFaceCount)
            {
                // Discard the ineligible tail in one linear pass instead of
                // performing a heap removal for every rejected edge.
                queue.Retain(candidate => Current(candidate) && WithinTolerance(candidate.A, candidate.B, candidate.Error), cancellation);
                filteredForTolerance = true;
            }

            if (!queue.TryDequeue(out var edge))
            {
                break;
            }

            updates.Advance(++evaluated, remaining, queue.Count);
            if (!Current(edge))
            {
                continue;
            }

            mayRetry[edge.A] = true;
            mayRetry[edge.B] = true;

            if (regionConstraint is { } constraint && !constraint.Contains(edge.Position))
            {
                continue;
            }

            if (remaining <= targetFaceCount && !WithinTolerance(edge.A, edge.B, edge.Error))
            {
                continue;
            }

            var a = vertices[edge.A];
            var b = vertices[edge.B];

            var sharedCount = 0;
            // Collect both vertex links while collecting their affected faces.
            // Offer has already classified the endpoints. Boundary() below
            // still handles a cache miss without changing the link order.
            affected.Clear();
            neighboursA.Clear();
            neighboursB.Clear();
            foreach (var face in adjacency.Faces(a.Id))
            {
                affected.Add(face);
                var incident = faces[face];
                incident.AddNeighbours(a.Id, neighboursA);
                if (incident.Contains(b.Id))
                {
                    if (sharedCount == shared.Length)
                    {
                        sharedCount++;
                        break;
                    }

                    shared[sharedCount++] = face;
                }
            }

            if (sharedCount is < 1 or > 2)
            {
                continue;
            }

            var commonFaces = shared[..sharedCount];
            foreach (var face in adjacency.Faces(b.Id))
            {
                faces[face].AddNeighbours(b.Id, neighboursB);
                if (!commonFaces.Contains(face))
                {
                    affected.Add(face);
                }
            }

            var sharedNeighbours = 0;
            var firstShared = -1;
            var secondShared = -1;
            foreach (var neighbour in neighboursA.Items)
            {
                if (neighboursB.Contains(neighbour))
                {
                    if (++sharedNeighbours > sharedCount)
                    {
                        break;
                    }

                    secondShared = firstShared;
                    firstShared = neighbour;
                }
            }

            if (sharedNeighbours != sharedCount)
            {
                continue;
            }

            if (Boundary(a.Id) && Boundary(b.Id) && sharedCount != 1)
            {
                continue;
            }

            var replacementTextureVertex = textureVertices == null ? -1 :
                textureVertices[edge.Position == b.Position ? edge.B : edge.A];
            var valid = true;
            proposed.Clear();
            oppositeEdges.Clear();
            foreach (var fi in affected.Items)
            {
                if (commonFaces.Contains(fi))
                {
                    continue;
                }

                var face = faces[fi];
                // Every surviving face in the two fans will contain the survivor.
                // Its unordered opposite edge uniquely identifies the new triangle.
                var moveA = face.A == edge.A || face.A == edge.B;
                var moveB = face.B == edge.A || face.B == edge.B;
                var moveC = face.C == edge.A || face.C == edge.B;
                var first = moveA ? face.B : face.A;
                var second = moveC ? face.B : face.C;
                var key = ((long)Math.Min(first, second) << 32) | (uint)Math.Max(first, second);
                if (!oppositeEdges.Add(key))
                {
                    valid = false;
                    break;
                }

                if (textureCoordinates != null && textureVertices != null &&
                    !SimplificationGeometry.PreservesUvOrientation(textureCoordinates, textureVertices.Span, face, edge.A, edge.B, replacementTextureVertex))
                {
                    valid = false;
                    break;
                }

                var oldA = vertices[face.A].Position;
                var oldB = vertices[face.B].Position;
                var oldC = vertices[face.C].Position;
                var oldNormal = (oldB - oldA).Cross(oldC - oldA);
                var prepared = new PreparedTriangle(new TriangleGeometry(
                    moveA ? edge.Position : oldA,
                    moveB ? edge.Position : oldB,
                    moveC ? edge.Position : oldC));
                proposed.Add(prepared);
                if (prepared.AreaScale < 1e-10 || oldNormal.Unit.Dot(prepared.Normal) < .25)
                {
                    valid = false;
                    break;
                }
            }

            if (!valid || !collisions.Allows(proposed.Items, affected.Items))
            {
                continue;
            }

            touched.Clear();
            foreach (var face in affected.Items)
            {
                var triangleVertices = faces[face];
                for (var corner = 0; corner < 3; corner++)
                {
                    touched.Add(triangleVertices[corner]);
                }
            }

            foreach (var fi in affected.Items)
            {
                var original = faces[fi];
                if (commonFaces.Contains(fi))
                {
                    for (var corner = 0; corner < 3; corner++)
                    {
                        adjacency.Remove(original[corner], fi);
                    }

                    removed[fi] = true;
                    remaining--;
                    continue;
                }

                // Removing and immediately re-adding an unchanged corner only
                // returns its same adjacency slot. Preserve it in place; only
                // the removed endpoint transfers its face to the survivor.
                if (original.Contains(edge.B))
                {
                    adjacency.Remove(edge.B, fi);
                    faces[fi] = original.Replace(edge.B, edge.A);
                    adjacency.Add(edge.A, fi);
                }
            }

            if (tolerances != null)
            {
                tolerances[edge.A] = Math.Min(tolerances[edge.A], tolerances[edge.B]);
            }

            if (textureVertices != null)
            {
                textureVertices[edge.A] = replacementTextureVertex;
            }

            a.Position = edge.Position;
            a.MergePlanes(b);
            b.Removed = true;
            vertices[edge.A] = a;
            vertices[edge.B] = b;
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

            revisions[edge.B] = -1;

            // Edges incident to the removed vertex no longer exist. Also drop
            // surviving-endpoint edges whose last face was removed by this cut.
            foreach (var neighbour in neighboursB.Items)
            {
                queue.Remove(edge.B, neighbour);
            }

            var previousSurvivorBoundary = boundaries[edge.A];
            boundaries[edge.A] = BoundaryState.Unknown;
            Neighbours(edge.A, updatedNeighbours);
            foreach (var neighbour in neighboursA.Items)
            {
                if (!updatedNeighbours.Contains(neighbour))
                {
                    queue.Remove(edge.A, neighbour);
                }
            }

            costChanged.Clear();
            costChanged.Add(edge.A);
            var neighbourhoodCount = 0;
            foreach (var vi in touched.Items)
            {
                if (vi == edge.B)
                {
                    continue;
                }

                if (neighbourhoodCount == neighbourhoods.Count)
                {
                    neighbourhoods.Add(new CollapseNeighbourhood());
                }

                var neighbourhood = neighbourhoods[neighbourhoodCount++];
                neighbourhood.Vertex = vi;
                neighbourhood.Measured = false;
                var previousBoundary = vi == edge.A ? previousSurvivorBoundary : boundaries[vi];
                if (vi != edge.A)
                {
                    // Only common neighbours lose an incident face. For the
                    // others the removed endpoint is at most renamed, so the
                    // number of faces on each incident edge stays the same.
                    if (vi == firstShared || vi == secondShared)
                    {
                        boundaries[vi] = BoundaryState.Unknown;
                    }

                    if (boundaries[vi] == BoundaryState.Unknown)
                    {
                        Neighbours(vi, neighbourhood.Neighbours);
                        neighbourhood.Measured = true;
                    }
                }
                if (previousBoundary != boundaries[vi])
                {
                    costChanged.Add(vi);
                }
            }

            // A candidate's cost depends on endpoint quadrics, positions and
            // boundary status. A topology-only edit still retries rejected
            // edges below, but need not rewrite every live candidate.
            foreach (var vi in costChanged.Items)
            {
                revisions[vi]++;
                // Every incident edge will be ranked again in this pass.
                mayRetry[vi] = false;
            }

            for (var index = 0; index < neighbourhoodCount; index++)
            {
                var neighbourhood = neighbourhoods[index];
                var vi = neighbourhood.Vertex;
                // When only the survivor changed, the only new or repriced
                // edge in this fan leads to it. Preserve the original order
                // by offering from the smaller endpoint, including ties.
                var survivorOnly = costChanged.Items.Length == 1 && vi != edge.A;
                if (survivorOnly && !mayRetry[vi])
                {
                    if (vi < edge.A && updatedNeighbours.Contains(vi))
                    {
                        Offer(vi, edge.A);
                    }

                    continue;
                }

                if (vi != edge.A && !neighbourhood.Measured)
                {
                    Neighbours(vi, neighbourhood.Neighbours);
                }

                // The survivor's neighbourhood was just measured. Its set is
                // unchanged until the next collapse, so enumerate it directly.
                var neighbours = vi == edge.A ? updatedNeighbours : neighbourhood.Neighbours;
                foreach (var n in neighbours.Items)
                {
                    if (vi < n || !touched.Contains(n))
                    {
                        var unchangedCost = !costChanged.Contains(vi) && !costChanged.Contains(n);
                        var retry = unchangedCost && mayRetry[vi] && mayRetry[n];
                        if (!unchangedCost || (retry && !queue.Contains(vi, n)))
                        {
                            Offer(vi, n, knownAbsent: unchangedCost);
                        }
                    }
                }
            }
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

        updates.Start(SimplificationPhase.Output, faces.Count, "triangles");
        var validatingRecovery = inputUnchangedFaces != null && outputUnchangedFaces != null;
        var result = validatingRecovery
            ? SimplificationGeometry.ValidationSurface(outputWork, out _, out _)
            : outputWork?.Surface() ?? new Surface();
        using var remapBuffer = work == null ? new PooledBuffer<int>(vertices.Count, -1) : null;
        IList<int> remap = work?.Filled(vertices.Count, -1, new IntRecordCodec(), cancellation) ?? remapBuffer!;
        var positionCodec = new PositionRecordCodec();
        var faceCodec = new FaceVerticesCodec();
        Span<int> output = stackalloc int[3];
        var originalTriangles = outputUnchangedFaces == null ? null : new SurfaceCollapseTriangleSource(sourceMesh);
        for (var i = 0; i < faces.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            updates.Advance(i);
            if (!removed[i])
            {
                var face = faces[i];
                if (outputUnchangedFaces != null)
                {
                    var currentTriangle = new TriangleGeometry(vertices[face.A].Position,
                        vertices[face.B].Position, vertices[face.C].Position);
                    outputUnchangedFaces.Add(inputUnchangedFaces?[i] != false && currentTriangle == originalTriangles!.Read(i));
                }

                for (var j = 0; j < 3; j++)
                {
                    var v = face[j];
                    var index = remap[v];
                    if (index < 0)
                    {
                        index = result.Vertices.Count;
                        remap[v] = index;
                        SimplificationGeometry.AddVertex(result, vertices[v].Position, positionCodec);
                        outputVertices?.Add(textureVertices == null ? v : textureVertices[v]);
                        outputStates?.Add(vertices[v]);
                        if (outputTolerances != null)
                        {
                            outputTolerances.Add(tolerances![v]);
                        }
                    }

                    output[j] = index;
                }

                SimplificationGeometry.AddFace(result, new FaceVertices(output[0], output[1], output[2]), faceCodec);
            }
        }

        updates.Complete(result.Faces.Count);
        return result;
    }
}
