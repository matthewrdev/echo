namespace Echo.Simplification;

internal static class CollapseWorkerPlanning
{
    public static long EstimateMemory(int faces, int vertices)
    {
        // Mutable faces, adjacency, initial edges and the candidate heap/index,
        // plus vertex quadrics and output maps. This is admission guidance, not
        // a reservation: resident lists still enforce the actual shared budget.
        return faces * 224L + vertices * 160L + 1048576;
    }

    public static int Workers(IEnumerable<long> estimates, int maximumWorkers, long availableBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumWorkers, 1);
        // Leave room for cached geometry and growth beyond the initial topology.
        var allowance = Math.Max(0, availableBytes - availableBytes / 8);
        var admitted = 0;
        var used = 0L;
        foreach (var estimate in estimates.OrderDescending().Take(maximumWorkers))
        {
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
