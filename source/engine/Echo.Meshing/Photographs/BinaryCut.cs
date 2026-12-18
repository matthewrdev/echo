using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Photographs;

internal sealed class BinaryCut
{
    private readonly CutBuffer<int> heads;
    private readonly CutBuffer<int> levels;
    private readonly CutBuffer<int> current;
    private readonly CutBuffer<int> queue;
    private readonly CutBuffer<int> path;
    private readonly CutBuffer<double> bottlenecks;
    private readonly CutBuffer<int> destinations;
    private readonly CutBuffer<int> next;
    private readonly CutBuffer<double> capacities;
    private int arcCount;
    private int nodeCount;

    public BinaryCut(int nodes, WorkBuffers? work = null, CancellationToken cancellation = default, int arcCapacity = 0)
    {
        heads = new CutBuffer<int>(nodes + 2, work, new IntRecordCodec(), cancellation);
        levels = new CutBuffer<int>(nodes + 2, work, new IntRecordCodec(), cancellation);
        current = new CutBuffer<int>(nodes + 2, work, new IntRecordCodec(), cancellation);
        queue = new CutBuffer<int>(nodes + 2, work, new IntRecordCodec(), cancellation);
        path = new CutBuffer<int>(nodes + 2, work, new IntRecordCodec(), cancellation);
        bottlenecks = new CutBuffer<double>(nodes + 2, work, new DoubleRecordCodec(), cancellation);
        destinations = new CutBuffer<int>(arcCapacity, work, new IntRecordCodec(), cancellation);
        next = new CutBuffer<int>(arcCapacity, work, new IntRecordCodec(), cancellation);
        capacities = new CutBuffer<double>(arcCapacity, work, new DoubleRecordCodec(), cancellation);
        Reset(nodes);
    }

    public void Reset(int nodes)
    {
        if (nodes < 0 || nodes > heads.Count - 2)
        {
            throw new ArgumentOutOfRangeException(nameof(nodes));
        }

        nodeCount = nodes + 2;
        arcCount = 0;
        heads.Fill(nodeCount, -1);
    }

    public void Unary(int node, double keep, double change)
    {
        var minimum = Math.Min(keep, change);
        Pair(nodeCount - 2, node, change - minimum, 0);
        Pair(node, nodeCount - 1, keep - minimum, 0);
    }

    public void Pair(int first, int second, double forward, double reverse)
    {
        // A pair with no initial capacity in either direction cannot carry
        // flow or acquire residual capacity. Keep both arcs of every other pair.
        if (forward == 0 && reverse == 0)
        {
            return;
        }

        if (arcCount + 2 > destinations.Count)
        {
            destinations.EnsureCount(arcCount + 2);
            next.EnsureCount(arcCount + 2);
            capacities.EnsureCount(arcCount + 2);
        }

        destinations[arcCount] = second;
        capacities[arcCount] = forward;
        next[arcCount] = heads[first];
        heads[first] = arcCount++;
        destinations[arcCount] = first;
        capacities[arcCount] = reverse;
        next[arcCount] = heads[second];
        heads[second] = arcCount++;
    }

    public void Solve(IList<bool> expansion, CancellationToken cancellation)
    {
        var source = nodeCount - 2;
        var sink = nodeCount - 1;
        if (expansion.Count < source)
        {
            throw new ArgumentException("Expected one output per active node.", nameof(expansion));
        }

        while (Levels(source, sink, cancellation))
        {
            heads.CopyTo(current, nodeCount);
            var depth = 0;
            var node = source;
            bottlenecks[0] = double.PositiveInfinity;
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                if (node == sink)
                {
                    var flow = bottlenecks[depth];
                    var restart = depth;
                    for (var index = 0; index < depth; index++)
                    {
                        var arc = path[index];
                        capacities[arc] -= flow;
                        capacities[arc ^ 1] += flow;
                        if (capacities[arc] <= 1e-10)
                        {
                            restart = Math.Min(restart, index);
                        }
                    }

                    depth = restart;
                    node = depth == 0 ? source : destinations[path[depth - 1]];
                    for (var index = 0; index < depth; index++)
                    {
                        bottlenecks[index + 1] = Math.Min(bottlenecks[index], capacities[path[index]]);
                    }

                    continue;
                }

                var edge = current[node];
                while (edge >= 0)
                {
                    if (capacities[edge] > 1e-10 && levels[destinations[edge]] == levels[node] + 1)
                    {
                        break;
                    }

                    edge = next[edge];
                }

                current[node] = edge;
                if (edge < 0)
                {
                    levels[node] = -1;
                    if (depth == 0)
                    {
                        break;
                    }

                    depth--;
                    node = depth == 0 ? source : destinations[path[depth - 1]];
                    current[node] = next[path[depth]];
                    continue;
                }

                path[depth] = edge;
                bottlenecks[depth + 1] = Math.Min(bottlenecks[depth], capacities[edge]);
                node = destinations[edge];
                depth++;
            }
        }

        for (var index = 0; index < source; index++)
        {
            expansion[index] = levels[index] < 0;
        }
    }

    private bool Levels(int source, int sink, CancellationToken cancellation)
    {
        levels.Fill(nodeCount, -1);
        levels[source] = 0;
        queue[0] = source;
        var count = 1;
        for (var index = 0; index < count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var node = queue[index];
            for (var arc = heads[node]; arc >= 0; arc = next[arc])
            {
                var destination = destinations[arc];
                if (capacities[arc] > 1e-10 && levels[destination] < 0)
                {
                    levels[destination] = levels[node] + 1;
                    // FIFO order has already labelled every possible predecessor
                    // of the sink on a shortest path. The final failed search
                    // still exhausts the queue to recover the full source set.
                    if (destination == sink)
                    {
                        return true;
                    }

                    queue[count++] = destination;
                }
            }
        }

        return false;
    }
}
