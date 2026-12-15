using Echo.Models;

namespace Echo.Fusion;

public sealed class FusionResourcePlanner : IFusionResourcePlanner
{
    private readonly Echo.Resources.IProcessingResourcePlanner planner;

    public FusionResourcePlanner(Echo.Resources.IProcessingResourcePlanner planner)
    {
        this.planner = planner;
    }

    public FusionResourcePlan Plan(Settings settings, long jobBudgetBytes = 0)
    {
        var resources = FusionMemoryBudget.Resolve(settings.FusionMemoryBudgetMb, planner.Hardware.MemoryBytes);
        if (jobBudgetBytes > 0 && resources.MemoryBudgetBytes > jobBudgetBytes)
        {
            // The run has already reserved its cache and native/managed overhead.
            resources = new FusionResourcePlan(jobBudgetBytes, (int)Math.Min(int.MaxValue, jobBudgetBytes / 256));
        }

        return resources;
    }
}
