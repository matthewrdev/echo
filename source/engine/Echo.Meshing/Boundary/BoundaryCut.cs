using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Photographs;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Boundary;

// Minimise the area of misclassified faces plus the length of the new
// contour. Independent depth votes otherwise leave very long sawtooth cuts.
// Optimise only the fringe. Interior neighbours are fixed to "keep".
internal static class BoundaryCut
{
    public static void Regularize(SurfaceGeometryReader reader, SurfaceTopology topology,
        IList<byte> flags, double span, double width, CancellationToken cancellation, WorkBuffers? work)
    {
        using var scratch = work?.CreateScope(preferResident: true);
        IList<int> nodes = scratch?.Filled(flags.Count, -1, new IntRecordCodec(), cancellation)
            ?? Enumerable.Repeat(-1, flags.Count).ToArray();
        var count = 0;
        for (var i = 0; i < flags.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if ((flags[i] & (BoundaryFaceFlags.Fringe | BoundaryFaceFlags.Remove)) != 0)
            {
                nodes[i] = count++;
            }
        }

        if (count == 0)
        {
            return;
        }

        // Three undirected edges plus one unary pair per node at most.
        using var lease = scratch?.TryReserveMemory(count * 164L + 4096);
        var graph = new BinaryCut(count, lease == null ? scratch : null, cancellation, checked(count * 6));
        var scale = 1000 / span;
        for (var i = 0; i < flags.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var node = nodes[i];
            if (node < 0)
            {
                continue;
            }

            var face = reader.Face(i);
            var triangle = reader.Triangle(face);
            var area = (triangle.B - triangle.A).Cross(triangle.C - triangle.A).Length * scale * scale * .5;
            var trim = (flags[i] & BoundaryFaceFlags.Remove) != 0;
            var supported = (flags[i] & BoundaryFaceFlags.Supported) != 0;
            var keepCost = trim ? area : 0;
            var trimCost = trim ? 0 : area * (supported ? 6 : 1);
            for (var e = 0; e < 3; e++)
            {
                var next = topology.Neighbours[3 * i + e];
                var length = (reader.Vertex(face[e]) - reader.Vertex(face[(e + 1) % 3])).Length * scale;
                var penalty = length * width;
                if (next < 0)
                {
                    if (trim)
                    {
                        keepCost += penalty * .5;
                    }
                }
                else if (nodes[next] < 0)
                {
                    trimCost += penalty;
                }
                else if (next > i)
                {
                    graph.Pair(node, nodes[next], penalty, penalty);
                }
            }

            graph.Unary(node, keepCost, trimCost);
        }

        IList<bool> changed = scratch?.Filled(count, false, new BoolRecordCodec(), cancellation) ?? new bool[count];
        graph.Solve(changed, cancellation);
        for (var i = 0; i < flags.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (nodes[i] >= 0)
            {
                flags[i] = changed[nodes[i]] ? BoundaryFaceFlags.Remove : (byte)0;
            }
        }
    }
}
