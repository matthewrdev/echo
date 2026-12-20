using Echo.Geometry;

namespace Echo.Meshing.Volumes;

// A cube always uses the same six tetrahedra, including on ambiguous faces.
// Compute their connectivity and winding once for each corner sign pattern.
internal sealed class VolumeCellPattern
{
    public VolumeCellPattern(int signs, ReadOnlySpan<Grid> offsets)
    {
        var edges = new List<VolumeCornerEdge>();
        var triangles = new List<VolumeCellTriangle>();
        ReadOnlySpan<int> tetrahedra = [0, 5, 1, 6, 0, 1, 2, 6, 0, 2, 3, 6,
            0, 3, 7, 6, 0, 7, 4, 6, 0, 4, 5, 6];
        Span<int> negative = stackalloc int[4];
        Span<int> positive = stackalloc int[4];
        for (var start = 0; start < tetrahedra.Length; start += 4)
        {
            var below = 0;
            var above = 0;
            foreach (var corner in tetrahedra.Slice(start, 4))
            {
                if ((signs & (1 << corner)) != 0)
                {
                    negative[below++] = corner;
                }
                else
                {
                    positive[above++] = corner;
                }
            }

            if (below == 0 || above == 0)
            {
                continue;
            }

            var direction = Position(offsets[positive[0]]) - Position(offsets[negative[0]]);
            if (below == 1 || above == 1)
            {
                var single = below == 1 ? negative[0] : positive[0];
                var opposite = below == 1 ? positive : negative;
                AddTriangle(Edge(single, opposite[0]), Edge(single, opposite[1]), Edge(single, opposite[2]), direction, offsets);
                continue;
            }

            var a = Edge(negative[0], positive[0]);
            var b = Edge(negative[0], positive[1]);
            var c = Edge(negative[1], positive[1]);
            var d = Edge(negative[1], positive[0]);
            // A tetrahedron's four crossings are coplanar. Split away from
            // removable face diagonals so each bend has exactly two incident
            // triangles with a common apex, even when both bends are removed.
            if (FaceDiagonal(edges[a], offsets) || FaceDiagonal(edges[c], offsets))
            {
                AddTriangle(a, b, d, direction, offsets);
                AddTriangle(b, c, d, direction, offsets);
            }
            else
            {
                AddTriangle(a, b, c, direction, offsets);
                AddTriangle(a, c, d, direction, offsets);
            }
        }

        Edges = edges.ToArray();
        Triangles = triangles.ToArray();

        int Edge(int first, int second)
        {
            for (var index = 0; index < edges.Count; index++)
            {
                if (Connects(edges[index], first, second))
                {
                    return index;
                }
            }

            edges.Add(new VolumeCornerEdge(first, second));
            return edges.Count - 1;
        }

        void AddTriangle(int a, int b, int c, V3 direction, ReadOnlySpan<Grid> corners)
        {
            // Winding of a tetrahedral cut depends only on signs. Determine
            // it at edge midpoints before joining adjacent triangles.
            var origin = Midpoint(edges[a], corners);
            var normal = (Midpoint(edges[b], corners) - origin).Cross(Midpoint(edges[c], corners) - origin);
            triangles.Add(normal.Dot(direction) > 0 ? new VolumeCellTriangle(a, b, c) : new VolumeCellTriangle(a, c, b));
        }
    }

    public VolumeCellPattern(VolumeCornerEdge[] edges, VolumeCellTriangle[] triangles)
    {
        Edges = edges;
        Triangles = triangles;
    }

    public VolumeCornerEdge[] Edges
    {
        get;
    }
    public VolumeCellTriangle[] Triangles
    {
        get;
    }

    public int EdgeIndex(int first, int second) => Array.FindIndex(Edges, edge => Connects(edge, first, second));

    private bool FaceDiagonal(VolumeCornerEdge edge, ReadOnlySpan<Grid> corners)
    {
        var step = Position(corners[edge.First]) - Position(corners[edge.Second]);
        return step.Dot(step) == 2;
    }

    private bool Connects(VolumeCornerEdge edge, int first, int second)
    {
        var forward = edge.First == first && edge.Second == second;
        var reverse = edge.First == second && edge.Second == first;
        return forward || reverse;
    }

    private V3 Position(Grid corner) => new(corner.X, corner.Y, corner.Z);

    private V3 Midpoint(VolumeCornerEdge edge, ReadOnlySpan<Grid> corners)
        => (Position(corners[edge.First]) + Position(corners[edge.Second])) * .5;
}
