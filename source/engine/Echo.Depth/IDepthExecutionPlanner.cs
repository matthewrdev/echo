using Echo.Models;

namespace Echo.Depth;

public interface IDepthExecutionPlanner
{
    DepthExecutionPlan Plan(ProjectData project, int cameraCount, long jobBudgetBytes = 0, int? depthMemoryBudgetMb = null);

    DepthExecutionPlan Plan(Settings settings, IReadOnlyList<Photo> aligned, long jobBudgetBytes = 0, int? depthMemoryBudgetMb = null);
}
