using Echo.Storage.Resources;

namespace Echo.Simplification;

// Regions share a read-only boundary index and join in spatial order. Admit
// the largest pending region that fits alongside the regions still running.
internal static class CollapseRegionScheduler
{
    internal static int TakeNext(Span<int> pending, ReadOnlySpan<long> estimates, long remainingBytes, bool idle)
    {
        for (var slot = 0; slot < pending.Length; slot++)
        {
            var region = pending[slot];
            if (idle || estimates[region] <= remainingBytes)
            {
                pending[(slot + 1)..].CopyTo(pending[slot..]);
                return region;
            }
        }

        return -1;
    }

    public static void Run(PooledBuffer<int> schedule, PooledBuffer<long> estimates, int maximumWorkers,
        long availableBytes, CancellationToken cancellation, Action<int> reduce)
    {
        var allowance = CollapseWorkerPlanning.Allowance(availableBytes);
        var remaining = allowance;
        var pending = schedule.Count;
        var running = new List<Task<int>>(maximumWorkers);
        try
        {
            while (pending > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                var next = running.Count < maximumWorkers
                    ? TakeNext(schedule.Span[..pending], estimates.Span, remaining, running.Count == 0)
                    : -1;
                if (next >= 0)
                {
                    pending--;
                    remaining -= estimates[next];
                    running.Add(Task.Run(() =>
                    {
                        reduce(next);
                        return next;
                    }, cancellation));
                    continue;
                }

                var finished = Task.WhenAny(running).GetAwaiter().GetResult();
                running.Remove(finished);
                var region = finished.GetAwaiter().GetResult();
                remaining += estimates[region];
            }
        }
        finally
        {
            // Never release the shared geometry while another worker can read it.
            Task.WhenAll(running).GetAwaiter().GetResult();
        }
    }
}
