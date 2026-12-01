using Echo.Models;

namespace Echo.Fusion;

public sealed class FusionResourcePlanner : IFusionResourcePlanner
{
    private const int AutomaticMaximumGridSamples = 64_000_000;

    public FusionResourcePlanner()
    {
    }

    public FusionResourcePlan Plan(Settings settings, long jobBudgetBytes = 0)
    {
        var resources = FusionMemoryBudget.Resolve(settings.FusionMemoryBudgetMb, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        if (jobBudgetBytes > 0 && resources.MemoryBudgetBytes > jobBudgetBytes)
        {
            // The run has already reserved its cache and native/managed overhead.
            resources = new FusionResourcePlan(jobBudgetBytes, (int)Math.Min(int.MaxValue, jobBudgetBytes / 256));
        }

        // Large RAM budgets must not turn Auto into an unbounded meshing job.
        // Bound candidate coverage, including its halo, without reducing the
        // memory available for integration or changing explicit voxel targets.
        if (settings.FusionVoxelSize == 0 && resources.MaximumGridSamples > AutomaticMaximumGridSamples)
        {
            return resources with
            {
                MaximumGridSamples = AutomaticMaximumGridSamples,
                WorkloadLimited = true
            };
        }

        return resources;
    }
}
