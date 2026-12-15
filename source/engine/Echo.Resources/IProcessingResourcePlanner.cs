using Echo.Models;

namespace Echo.Resources;

public interface IProcessingResourcePlanner
{
    ResourceHardware Hardware
    {
        get;
    }
    ResourceSession? Current
    {
        get;
    }
    ResourceSession BeginStage(ProcessingResourcePlan plan, string stage, Action<string, double, string>? measure = null,
        IWorkPacing? pacing = null, int maximumWorkers = int.MaxValue);
    ProcessingResourcePlan PlanMobile(int fusionMegabytes);
    long ScratchBudget(string directory, long configuredBytes);
    ProcessingMemoryTracker CreateTracker();
    ProcessingResourcePlan Plan(Settings settings);
    ProcessingResourcePlan PlanStage(ProcessingResourcePlan resources, string stage);
}
