using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Texturing.Charts;

public sealed class TextureChartWorkerPlanner : ITextureChartWorkerPlanner
{
    private readonly IProcessingResourcePlanner resources;

    public TextureChartWorkerPlanner(IProcessingResourcePlanner resources)
    {
        this.resources = resources;
    }

    public int Count(Settings settings, int regions)
    {
        if (regions < 2)
        {
            return 1;
        }

        var plan = resources.Plan(new Settings
        {
            ProcessingMemoryBudgetMb = settings.ProcessingMemoryBudgetMb,
            ProcessingDiskBudgetMb = settings.ProcessingDiskBudgetMb,
            ProcessingMemoryMode = settings.ProcessingMemoryMode
        });
        // Leave the main geometry and output budget untouched. Each worker has
        // its own sparse matrices, seam topology and recursive chart scratch.
        var scratchBytes = Math.Max(8L * 1024 * 1024, settings.TextureChartFaces * 8192L);
        var memoryWorkers = Math.Max(1, plan.HeadroomBytes / scratchBytes);
        return (int)Math.Min(Math.Min(8, Environment.ProcessorCount), Math.Min(regions, memoryWorkers));
    }
}
