using System.Runtime.InteropServices;
using Echo.Models;
using Echo.Storage;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Simplification;

internal sealed class CollapseTopology
{
    private readonly Dictionary<int, int> edgeCounts = new();
    private readonly LocalSet<int> boundaryNeighbours = new();

    public CollapseTopology(Surface sourceMesh, IReadOnlyList<Vertex>? initialVertices, WorkBuffers? work,
        PooledBuffer<bool>? removedBuffer, SimplificationProgress updates, CancellationToken cancellation)
    {
        var adjacencyRecords = work == null ? 0 : sourceMesh.Vertices.Count;
        updates.Start(SimplificationPhase.Vertices, sourceMesh.Vertices.Count + (long)adjacencyRecords, "records");
        Adjacency = new VertexFacesStore(sourceMesh.Vertices.Count, work, cancellation, count => updates.Advance(work == null ? 0 : count));
        Vertices = work?.List(new VertexRecordCodec()) ?? new List<Vertex>(sourceMesh.Vertices.Count);
        Revisions = work?.List(new IntRecordCodec()) ?? new List<int>(sourceMesh.Vertices.Count);
        Boundaries = work?.List(new BoundaryStateRecordCodec()) ?? new List<BoundaryState>(sourceMesh.Vertices.Count);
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
            Vertices.Add(vertex);
            Revisions.Add(0);
            Boundaries.Add(BoundaryState.Unknown);
            updates.Advance(adjacencyRecords + (long)index + 1);
        }

        updates.Complete();
        updates.Start(SimplificationPhase.Triangles, sourceMesh.Faces.Count, "triangles");
        Faces = work?.List(new FaceVerticesCodec()) ?? new List<FaceVertices>(sourceMesh.Faces.Count);
        Removed = work?.List(new BoolRecordCodec()) ?? removedBuffer!;
        foreach (var face in SimplificationGeometry.Faces(sourceMesh))
        {
            cancellation.ThrowIfCancellationRequested();
            Faces.Add(face);
            if (work != null)
            {
                Removed.Add(false);
            }

            updates.Advance(Faces.Count);
        }

        updates.Complete();
        InitializeQuadrics(initialVertices == null, updates, cancellation);
    }

    public IList<Vertex> Vertices
    {
        get;
    }
    public IList<FaceVertices> Faces
    {
        get;
    }
    public IList<bool> Removed
    {
        get;
    }
    public IList<int> Revisions
    {
        get;
    }
    public IList<BoundaryState> Boundaries
    {
        get;
    }
    public VertexFacesStore Adjacency
    {
        get;
    }

    private void InitializeQuadrics(bool accumulate, SimplificationProgress updates, CancellationToken cancellation)
    {
        updates.Start(SimplificationPhase.Quadrics, Faces.Count, "triangles");
        Adjacency.Initialize(Faces, cancellation);
        var planeFaces = accumulate ? Faces.Count : 0;
        for (var i = 0; i < planeFaces; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            updates.Advance(i);
            var f = Faces[i];

            var a = Vertices[f[0]].Position;
            var normal = (Vertices[f[1]].Position - a).Cross(Vertices[f[2]].Position - a).Unit;
            var contribution = new Quadric(normal, a, 1);
            for (var corner = 0; corner < 3; corner++)
            {
                var v = f[corner];
                var vertex = Vertices[v];
                vertex.PlaneCount++;
                vertex.Accumulate(contribution);
                Vertices[v] = vertex;
            }
        }

        updates.Complete();
    }

    public InitialEdgeIndex IndexEdges(bool restored, bool captureOnly, IList<double>? tolerances,
        IReadOnlyList<bool>? lockedVertices, int estimatedEdges, WorkBuffers? edgeScratch,
        SimplificationProgress updates, CancellationToken cancellation, out bool completeIncidence)
    {
        updates.Start(SimplificationPhase.Edges, Faces.Count, "triangles");
        var indexedFaces = 0;
        // With distinct corners every incident face contributes exactly once
        // to an undirected edge. Joined regions may omit fixed edges entirely.
        completeIncidence = !restored && !captureOnly;
        // Joined regions carry the original plane and boundary constraints.
        // Only this pass can omit fixed edges from the candidate index.
        var joinedTolerances = restored ? tolerances : null;
        var edgeCapacity = joinedTolerances == null ? Faces.Count : estimatedEdges;
        var edges = new InitialEdgeIndex(edgeCapacity, edgeScratch, cancellation);
        foreach (var f in Faces)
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

                edges.Add(a, b, !restored ? faceIndex : -1);
            }
        }

        updates.Complete();
        updates.Start(SimplificationPhase.Boundaries, edges.Count, "edges");
        if (!restored)
        {
            AccumulateBoundaries(edges, completeIncidence, lockedVertices, tolerances, updates, cancellation);
        }

        updates.Complete();
        return edges;
    }

    private void AccumulateBoundaries(InitialEdgeIndex edges, bool completeIncidence, IReadOnlyList<bool>? lockedVertices,
        IList<double>? tolerances, SimplificationProgress updates, CancellationToken cancellation)
    {
        var constrainedEdges = 0;
        if (completeIncidence)
        {
            for (var i = 0; i < Boundaries.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (Movable(i))
                {
                    Boundaries[i] = BoundaryState.Interior;
                }
            }
        }

        bool Movable(int index) =>
            (lockedVertices == null || !lockedVertices[index]) && (tolerances == null || tolerances[index] != 0);

        // Constrain open boundaries in their own perpendicular planes. On a flat
        // patch, face quadrics alone have zero cost for cutting away its corners.
        foreach (var edge in edges.Records)
        {
            cancellation.ThrowIfCancellationRequested();
            updates.Advance(constrainedEdges++);

            // For a self-edge the original incident-face test counts every
            // face containing that vertex, even if it has no repeated corner.
            var sharedFace = edge.SoleFace;
            if (sharedFace < 0 || (edge.A == edge.B && Adjacency.Count(edge.A) != 1))
            {
                continue;
            }

            var vertexA = Vertices[edge.A];
            var vertexB = Vertices[edge.B];
            var f = Faces[sharedFace];
            var a = vertexA.Position;
            var b = vertexB.Position;
            var origin = Vertices[f[0]].Position;
            var faceNormal = (Vertices[f[1]].Position - origin).Cross(Vertices[f[2]].Position - origin).Unit;
            var normal = (b - a).Cross(faceNormal).Unit;
            var contribution = new Quadric(normal, a, 100);
            for (var endpoint = 0; endpoint < 2; endpoint++)
            {
                var vi = endpoint == 0 ? edge.A : edge.B;
                if (completeIncidence && Boundaries[vi] != BoundaryState.Unknown)
                {
                    Boundaries[vi] = BoundaryState.Boundary;
                }

                var vertex = endpoint == 0 ? vertexA : vertexB;
                vertex.Accumulate(contribution);
                Vertices[vi] = vertex;
            }
        }
    }

    public void Neighbours(int vertex, LocalSet<int> result)
    {
        result.Clear();
        var measureBoundary = Boundaries[vertex] == BoundaryState.Unknown;
        if (measureBoundary)
        {
            edgeCounts.Clear();
        }

        foreach (var face in Adjacency.Faces(vertex))
        {
            var triangleVertices = Faces[face];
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

            Boundaries[vertex] = hasBoundary ? BoundaryState.Boundary : BoundaryState.Interior;
        }
    }

    public bool Boundary(int vertex)
    {
        var cached = Boundaries[vertex];
        if (cached != BoundaryState.Unknown)
        {
            return cached == BoundaryState.Boundary;
        }

        Neighbours(vertex, boundaryNeighbours);
        return Boundaries[vertex] == BoundaryState.Boundary;
    }
}
