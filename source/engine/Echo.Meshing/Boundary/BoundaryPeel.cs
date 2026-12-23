using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Boundary;

internal static class BoundaryPeel
{
    // Only peel from the longest existing perimeter. A face with one exposed
    // edge must introduce a new boundary vertex. Removing it otherwise can
    // merge an interior hole with the exterior or detach a supported patch.
    public static int Apply(SurfaceGeometryReader reader, int vertices, SurfaceTopology topology,
        IList<byte> flags, CancellationToken cancellation, WorkBuffers? work, bool subject = false)
    {
        IList<int> parents = work?.Filled(vertices, -1, new IntRecordCodec(), cancellation)
            ?? Enumerable.Repeat(-1, vertices).ToArray();
        IList<double> lengths = work?.Filled(vertices, 0d, new DoubleRecordCodec(), cancellation) ?? new double[vertices];
        IList<byte> border = work?.Filled(vertices, (byte)0, new ByteRecordCodec(), cancellation) ?? new byte[vertices];
        var longest = -1;
        for (var i = 0; i < flags.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var edge = 0; edge < 3; edge++)
            {
                if (topology.Neighbours[3 * i + edge] >= 0)
                {
                    continue;
                }

                var face = reader.Face(i);
                var first = face[edge];
                var second = face[(edge + 1) % 3];
                var a = topology.WeldedVertices[first];
                var b = topology.WeldedVertices[second];
                border[a] = 1;
                border[b] = 1;
                a = Root(parents, a);
                b = Root(parents, b);
                if (a != b)
                {
                    if (parents[a] > parents[b])
                    {
                        (a, b) = (b, a);
                    }

                    parents[a] += parents[b];
                    parents[b] = a;
                    lengths[a] += lengths[b];
                }

                lengths[a] += (reader.Vertex(first) - reader.Vertex(second)).Length;
                if (longest < 0 || lengths[a] >= lengths[longest])
                {
                    longest = a;
                }
            }
        }

        if (longest < 0)
        {
            return 0;
        }

        for (var i = 0; i < vertices; i++)
        {
            if (border[i] == 1 && Root(parents, i) == longest)
            {
                border[i] = 2;
            }
        }

        IList<int> queue = work?.Filled(flags.Count, 0, new IntRecordCodec(), cancellation) ?? new int[flags.Count];
        var count = 0;
        for (var i = 0; i < flags.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            if ((flags[i] & BoundaryFaceFlags.Remove) == 0)
            {
                continue;
            }

            var face = reader.Face(i);
            for (var e = 0; e < 3; e++)
            {
                if (topology.Neighbours[i * 3 + e] < 0 && border[topology.WeldedVertices[face[e]]] == 2)
                {
                    queue[count++] = i;
                    flags[i] |= BoundaryFaceFlags.Queued;
                    break;
                }
            }
        }

        var removed = 0;
        var head = 0;
        while (count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var i = queue[head];
            head = (head + 1) % queue.Count;
            count--;
            flags[i] &= 127;
            var face = reader.Face(i);
            var exposed = 0;
            var opposite = -1;
            var touchesHole = false;
            for (var edge = 0; edge < 3; edge++)
            {
                var neighbour = topology.Neighbours[3 * i + edge];
                touchesHole |= border[topology.WeldedVertices[face[edge]]] == 1;
                if (neighbour < 0 || (flags[neighbour] & BoundaryFaceFlags.Removed) != 0)
                {
                    exposed++;
                    opposite = topology.WeldedVertices[face[(edge + 2) % 3]];
                }
            }

            var legal = exposed == 2 || (exposed == 1 && border[opposite] == 0);
            // A subject crop may consume whole peripheral openings. Still
            // require a path from the exterior, so gaps in the camera field
            // cannot punch new holes inside the subject.
            if (!subject && (!legal || touchesHole))
            {
                continue;
            }

            flags[i] |= BoundaryFaceFlags.Removed;
            removed++;
            if (opposite >= 0)
            {
                border[opposite] = 2;
            }

            for (var edge = 0; edge < 3; edge++)
            {
                var next = topology.Neighbours[3 * i + edge];
                if (next >= 0 && (flags[next] & (BoundaryFaceFlags.Remove | BoundaryFaceFlags.Removed | BoundaryFaceFlags.Queued)) == BoundaryFaceFlags.Remove)
                {
                    queue[(head + count) % queue.Count] = next;
                    count++;
                    flags[next] |= BoundaryFaceFlags.Queued;
                }
            }
        }

        return removed;
    }

    private static int Root(IList<int> parents, int index)
    {
        while (parents[index] >= 0)
        {
            index = parents[index];
        }

        return index;
    }
}
