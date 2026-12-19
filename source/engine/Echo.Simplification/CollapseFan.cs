using Echo.Geometry;
using Echo.Storage.Resources;

namespace Echo.Simplification;

internal ref struct CollapseFan
{
    private readonly CollapseTopology topology;
    private readonly Span<int> shared;
    private readonly LocalSet<long> oppositeEdges = new();
    private FanBuffer<int> affected;
    private FanBuffer<PreparedTriangle> proposed;
    private int sharedCount;
    private int replacementTextureVertex;

    public CollapseFan(CollapseTopology topology, Span<int> shared, Span<int> affected, Span<PreparedTriangle> proposed)
    {
        this.topology = topology;
        this.shared = shared;
        this.affected = new FanBuffer<int>(affected);
        this.proposed = new FanBuffer<PreparedTriangle>(proposed);
    }

    public LocalSet<int> NeighboursA { get; } = new();
    public LocalSet<int> NeighboursB { get; } = new();
    public LocalSet<int> Touched { get; } = new();
    public int FirstShared
    {
        get; private set;
    }
    public int SecondShared
    {
        get; private set;
    }

    public bool TryCollect(int a, int b)
    {
        sharedCount = 0;
        // Collect both vertex links while collecting their affected faces.
        // Offer has already classified the endpoints. Boundary() below
        // still handles a cache miss without changing the link order.
        affected.Clear();
        NeighboursA.Clear();
        NeighboursB.Clear();
        foreach (var face in topology.Adjacency.Faces(a))
        {
            affected.Add(face);
            var incident = topology.Faces[face];
            incident.AddNeighbours(a, NeighboursA);
            if (incident.Contains(b))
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
            return false;
        }

        var commonFaces = shared[..sharedCount];
        foreach (var face in topology.Adjacency.Faces(b))
        {
            topology.Faces[face].AddNeighbours(b, NeighboursB);
            if (!commonFaces.Contains(face))
            {
                affected.Add(face);
            }
        }

        var sharedNeighbours = 0;
        FirstShared = -1;
        SecondShared = -1;
        foreach (var neighbour in NeighboursA.Items)
        {
            if (NeighboursB.Contains(neighbour))
            {
                if (++sharedNeighbours > sharedCount)
                {
                    break;
                }

                SecondShared = FirstShared;
                FirstShared = neighbour;
            }
        }

        if (sharedNeighbours != sharedCount)
        {
            return false;
        }

        var bothOnBoundary = topology.Boundary(a) && topology.Boundary(b);
        return !bothOnBoundary || sharedCount == 1;
    }

    public bool Allows(in Candidate edge, in Vertex b, IList<double[]>? textureCoordinates,
        PooledBuffer<int>? textureVertices, CollapseCollisionGuard collisions)
    {
        var commonFaces = shared[..sharedCount];
        replacementTextureVertex = textureVertices == null ? -1 :
            textureVertices[edge.Position == b.Position ? edge.B : edge.A];
        proposed.Clear();
        oppositeEdges.Clear();
        foreach (var fi in affected.Items)
        {
            if (commonFaces.Contains(fi))
            {
                continue;
            }

            var face = topology.Faces[fi];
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
                return false;
            }

            var textured = textureCoordinates != null && textureVertices != null;
            if (textured && !SimplificationGeometry.PreservesUvOrientation(textureCoordinates!, textureVertices!.Span,
                face, edge.A, edge.B, replacementTextureVertex))
            {
                return false;
            }

            var oldA = topology.Vertices[face.A].Position;
            var oldB = topology.Vertices[face.B].Position;
            var oldC = topology.Vertices[face.C].Position;
            var oldNormal = (oldB - oldA).Cross(oldC - oldA);
            var prepared = new PreparedTriangle(new TriangleGeometry(
                moveA ? edge.Position : oldA,
                moveB ? edge.Position : oldB,
                moveC ? edge.Position : oldC));
            proposed.Add(prepared);
            if (prepared.AreaScale < 1e-10 || oldNormal.Unit.Dot(prepared.Normal) < .25)
            {
                return false;
            }
        }

        return collisions.Allows(proposed.Items, affected.Items);
    }

    public int Apply(in Candidate edge, ref Vertex a, ref Vertex b, PooledBuffer<int>? textureVertices, IList<double>? tolerances)
    {
        var commonFaces = shared[..sharedCount];
        var removedCount = 0;
        Touched.Clear();
        foreach (var face in affected.Items)
        {
            var triangleVertices = topology.Faces[face];
            for (var corner = 0; corner < 3; corner++)
            {
                Touched.Add(triangleVertices[corner]);
            }
        }

        foreach (var fi in affected.Items)
        {
            var original = topology.Faces[fi];
            if (commonFaces.Contains(fi))
            {
                for (var corner = 0; corner < 3; corner++)
                {
                    topology.Adjacency.Remove(original[corner], fi);
                }

                topology.Removed[fi] = true;
                removedCount++;
                continue;
            }

            // Removing and immediately re-adding an unchanged corner only
            // returns its same adjacency slot. Preserve it in place; only
            // the removed endpoint transfers its face to the survivor.
            if (original.Contains(edge.B))
            {
                topology.Adjacency.Remove(edge.B, fi);
                topology.Faces[fi] = original.Replace(edge.B, edge.A);
                topology.Adjacency.Add(edge.A, fi);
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
        topology.Vertices[edge.A] = a;
        topology.Vertices[edge.B] = b;
        return removedCount;
    }

    public void Dispose()
    {
        affected.Dispose();
        proposed.Dispose();
    }
}
