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
        // Budget ten extra bytes per face for the additional leaves
        // in the four-way tree, including their parent records.
        return faces * 282L + vertices * 160L + 1048576;
    }

    public static int Workers(ReadOnlySpan<long> estimates, int maximumWorkers, long availableBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumWorkers, 1);
        // Leave room for cached geometry and growth beyond the initial topology.
        var allowance = Math.Max(0, availableBytes - availableBytes / 8);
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
        return Math.Max(1, admitted);
    }
}
