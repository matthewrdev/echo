using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Simplification;

internal static class CollapseWorkerPlanning
{
    public static long EstimateMemory(int faces, int vertices)
    {
        // Mutable faces, adjacency, initial edges and the candidate heap/index,
        // plus vertex quadrics and output maps. This is admission guidance, not
        // a reservation: resident lists still enforce the actual shared budget.
        // Include the mutable collision BVH, face order and leaf lookup.
        // Allow for four-way tree parents and the per-leaf separation masks.
        // Include one incident face index per initial edge (~1.5 edges per face).
        return faces * 292L + vertices * 160L + 1048576;
    }

    internal static long Allowance(long availableBytes) => Math.Max(0, availableBytes - availableBytes / 8);

    public static int Workers(ReadOnlySpan<long> estimates, int maximumWorkers, long availableBytes,
        Action<OperationProgress>? progress = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumWorkers, 1);
        // Leave room for cached geometry and growth beyond the initial topology.
        var allowance = Allowance(availableBytes);
        using var buffer = estimates.Length > 64 ? new PooledBuffer<long>(estimates.Length) : null;
        Span<long> ordered = buffer == null ? stackalloc long[estimates.Length] : buffer.Span;
        estimates.CopyTo(ordered);
        ordered.Sort();
        var admitted = 0;
        var used = 0L;
        for (var index = ordered.Length - 1; index >= 0 && admitted < maximumWorkers; index--)
        {
            var estimate = ordered[index];
            if (admitted > 0 && estimate > allowance - used)
            {
                break;
            }

            used += estimate;
            admitted++;
        }

        // A mesh larger than the budget still runs through the paged fallback.
        var workers = Math.Max(1, admitted);
        if (progress != null)
        {
            const double mib = 1048576;
            var next = ordered.Length - admitted - 1;
            var limit = next >= 0 && admitted < maximumWorkers
                ? $" Another region needs {ordered[next] / mib:N1} MiB."
                : "";
            progress(new OperationProgress("Parallel edge collapse",
                $"The largest {workers} of {ordered.Length} regions can start together (worker limit {maximumWorkers}). " +
                $"Available {availableBytes / mib:N1} MiB, allowance {allowance / mib:N1} MiB, estimated use {used / mib:N1} MiB.{limit}",
                0, null, "candidates"));
        }

        return workers;
    }
}
