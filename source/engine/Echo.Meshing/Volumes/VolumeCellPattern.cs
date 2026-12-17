namespace Echo.Meshing.Volumes;

// Topology depends only on corner signs. Interpolation, welding at zero
// and winding still use the actual samples in the original traversal order.
internal sealed class VolumeCellPattern
{
    public VolumeCellPattern(int signs)
    {
        // Every cube uses the same body diagonal. Shared cube faces therefore
        // have identical subdivisions, including ambiguous saddle configurations.
        ReadOnlySpan<int> tetrahedra = [0, 5, 1, 6, 0, 1, 2, 6, 0, 2, 3, 6,
            0, 3, 7, 6, 0, 7, 4, 6, 0, 4, 5, 6];
        var edges = new List<VolumeCornerEdge>();
        var triangles = new List<VolumeCellTriangle>();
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

            var inside = negative[0];
            var outside = positive[0];
            if (below == 1 || above == 1)
            {
                var single = below == 1 ? inside : outside;
                var opposite = below == 1 ? positive : negative;
                triangles.Add(new VolumeCellTriangle(Edge(single, opposite[0]), Edge(single, opposite[1]),
                    Edge(single, opposite[2]), inside, outside));
                continue;
            }

            var a = Edge(inside, outside);
            var b = Edge(inside, positive[1]);
            var c = Edge(negative[1], positive[1]);
            var d = Edge(negative[1], outside);
            triangles.Add(new VolumeCellTriangle(a, b, c, inside, outside));
            triangles.Add(new VolumeCellTriangle(a, c, d, inside, outside));
        }

        Edges = edges.ToArray();
        Triangles = triangles.ToArray();

        int Edge(int first, int second)
        {
            for (var index = 0; index < edges.Count; index++)
            {
                var edge = edges[index];
                var forward = edge.First == first && edge.Second == second;
                var reverse = edge.First == second && edge.Second == first;
                if (forward || reverse)
                {
                    return index;
                }
            }

            edges.Add(new VolumeCornerEdge(first, second));
            return edges.Count - 1;
        }
    }

    public VolumeCornerEdge[] Edges
    {
        get;
    }
    public VolumeCellTriangle[] Triangles
    {
        get;
    }
}
