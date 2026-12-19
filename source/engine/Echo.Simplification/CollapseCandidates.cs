using Echo.Geometry;

namespace Echo.Simplification;

internal sealed class CollapseCandidates
{
    private readonly LocalSet<int> updatedNeighbours = new();
    private readonly LocalSet<int> costChanged = new();
    private readonly List<CollapseNeighbourhood> neighbourhoods = new();
    private readonly CollapseTopology topology;
    private readonly CollapseCandidateQueue queue;
    private readonly IReadOnlyList<bool>? lockedVertices;
    private readonly IList<double>? tolerances;
    private readonly double detailTolerance;
    private readonly bool textured;

    public CollapseCandidates(CollapseTopology topology,
        CollapseCandidateQueue queue,
        IReadOnlyList<bool>? lockedVertices,
        IList<double>? tolerances,
        double detailTolerance,
        bool textured)
    {
        this.topology = topology;
        this.queue = queue;
        this.lockedVertices = lockedVertices;
        this.tolerances = tolerances;
        this.detailTolerance = detailTolerance;
        this.textured = textured;
    }

    public RankedEdge Rank(Edge edge) =>
        Rank(edge.A, edge.B, topology.Vertices[edge.A], topology.Vertices[edge.B]);

    public void Offer(int a, int b, bool enforceTolerance, bool knownAbsent = false)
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

        var va = topology.Vertices[a];
        var vb = topology.Vertices[b];
        if (va.Removed || vb.Removed)
        {
            return;
        }

        var rank = Rank(a, b, va, vb);
        if (enforceTolerance && !WithinTolerance(a, b, rank.Candidate.Error))
        {
            if (!knownAbsent)
            {
                queue.Remove(a, b);
            }

            return;
        }

        queue.Offer(rank.Candidate, rank.Priority, knownAbsent);
    }

    private RankedEdge Rank(int a, int b, in Vertex va, in Vertex vb)
    {
        var aBoundary = topology.Boundary(a);
        var bBoundary = topology.Boundary(b);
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
            optionCount = textured ? 2 : 3;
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
        return new RankedEdge(new Candidate(a, b, topology.Revisions[a], topology.Revisions[b], bestPoint, best), priority);
    }

    public bool WithinTolerance(int a, int b, double error)
    {
        var tolerance = tolerances == null ? detailTolerance : Math.Min(tolerances[a], tolerances[b]);
        return tolerance > 0 && error <= tolerance * tolerance;
    }

    public bool Current(Candidate candidate)
    {
        // Check compact revision stamps before decoding full vertices.
        // Candidates rejected by Offer still need this topology guard.
        return topology.Revisions[candidate.A] == candidate.RevisionA && topology.Revisions[candidate.B] == candidate.RevisionB;
    }

    public void Refresh(in Candidate edge, in CollapseFan fan, IList<bool> mayRetry, bool enforceTolerance)
    {
        topology.Revisions[edge.B] = -1;

        // Edges incident to the removed vertex no longer exist. Also drop
        // surviving-endpoint edges whose last face was removed by this cut.
        foreach (var neighbour in fan.NeighboursB.Items)
        {
            queue.Remove(edge.B, neighbour);
        }

        var previousSurvivorBoundary = topology.Boundaries[edge.A];
        topology.Boundaries[edge.A] = BoundaryState.Unknown;
        topology.Neighbours(edge.A, updatedNeighbours);
        foreach (var neighbour in fan.NeighboursA.Items)
        {
            if (!updatedNeighbours.Contains(neighbour))
            {
                queue.Remove(edge.A, neighbour);
            }
        }

        var count = MeasureChanges(edge, fan, previousSurvivorBoundary);
        Reprice(edge, fan.Touched, mayRetry, enforceTolerance, count);
    }

    private int MeasureChanges(in Candidate edge, in CollapseFan fan, BoundaryState previousSurvivorBoundary)
    {
        costChanged.Clear();
        costChanged.Add(edge.A);
        var neighbourhoodCount = 0;
        foreach (var vi in fan.Touched.Items)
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
            var previousBoundary = vi == edge.A ? previousSurvivorBoundary : topology.Boundaries[vi];
            if (vi != edge.A)
            {
                // Only common neighbours lose an incident face. For the
                // others the removed endpoint is at most renamed, so the
                // number of faces on each incident edge stays the same.
                if (vi == fan.FirstShared || vi == fan.SecondShared)
                {
                    topology.Boundaries[vi] = BoundaryState.Unknown;
                }

                if (topology.Boundaries[vi] == BoundaryState.Unknown)
                {
                    topology.Neighbours(vi, neighbourhood.Neighbours);
                    neighbourhood.Measured = true;
                }
            }
            if (previousBoundary != topology.Boundaries[vi])
            {
                costChanged.Add(vi);
            }
        }

        return neighbourhoodCount;
    }

    private void Reprice(in Candidate edge, LocalSet<int> touched, IList<bool> mayRetry, bool enforceTolerance, int neighbourhoodCount)
    {
        // A candidate's cost depends on endpoint quadrics, positions and
        // boundary status. A topology-only edit still retries rejected
        // edges below, but need not rewrite every live candidate.
        foreach (var vi in costChanged.Items)
        {
            topology.Revisions[vi]++;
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
                    Offer(vi, edge.A, enforceTolerance);
                }

                continue;
            }

            if (vi != edge.A && !neighbourhood.Measured)
            {
                topology.Neighbours(vi, neighbourhood.Neighbours);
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
                        Offer(vi, n, enforceTolerance, knownAbsent: unchangedCost);
                    }
                }
            }
        }
    }
}
