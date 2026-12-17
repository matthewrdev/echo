using System.Runtime.CompilerServices;
using Echo.Resources;
using Echo.Storage.Resources;

namespace Echo.Simplification;

internal static class InitialCandidateRanking
{
    public static bool TryRank(InitialEdgeIndex edges, CollapseCandidateQueue queue, SimplificationProgress updates,
        WorkBuffers? work, ResourceSession? resources, Func<Edge, RankedEdge> rank, CancellationToken cancellation)
    {
        const int capacity = 16384;
        if (edges.Count < 4 * capacity)
        {
            return false;
        }

        resources ??= work?.Resources;
        var limit = Math.Min(6, ResourceSizing.Processors());
        using var lease = resources?.TryAcquire(new ResourceRequest("Rank collapse candidates", edges.Count, 0, limit), cancellation);
        var workers = lease?.Allocation.Workers ?? (resources == null ? limit : 1);
        if (workers < 2)
        {
            return false;
        }

        var bytes = capacity * (Unsafe.SizeOf<Edge>() + Unsafe.SizeOf<RankedEdge>());
        using var reservation = work?.TryReserveMemory(bytes);
        if (work != null && reservation == null)
        {
            return false;
        }

        using var batch = new PooledBuffer<Edge>(capacity);
        using var scores = new PooledBuffer<RankedEdge>(capacity);
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        var completed = 0;
        var count = 0;
        foreach (var edge in edges.Edges())
        {
            batch[count++] = edge;
            if (count == capacity)
            {
                Publish(count);
                count = 0;
            }
        }

        if (count > 0)
        {
            Publish(count);
        }

        return true;

        void Publish(int length)
        {
            const int block = 512;
            Parallel.For(0, (length + block - 1) / block, options, part =>
            {
                var end = Math.Min(length, (part + 1) * block);
                for (var i = part * block; i < end; i++)
                {
                    scores[i] = rank(batch[i]);
                }
            });

            // The queue and progress callback have a single writer. Preserve
            // insertion order even for identical costs across batch boundaries.
            for (var i = 0; i < length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var item = scores[i];
                queue.Offer(item.Candidate, item.Priority, knownAbsent: true);
                updates.Advance(++completed);
            }
        }
    }
}
