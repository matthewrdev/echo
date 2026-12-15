using Echo.Resources;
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

    public bool UsesReservations => resources.Current != null;

    public ResourceLease? Reserve(Settings settings, int workers, CancellationToken cancellation)
    {
        return resources.Current?.TryAcquire(new ResourceRequest("Texture charts", workers, ScratchBytes(settings), workers), cancellation);
    }

    private long ScratchBytes(Settings settings) => Math.Max(8L * 1024 * 1024, settings.TextureChartFaces * 8192L);

    public int Count(Settings settings, int regions)
    {
        if (regions < 2)
        {
            return 1;
        }

        var stage = resources.Current;
        var plan = stage?.Plan ?? resources.Plan(new Settings
        {
            ProcessingMemoryBudgetMb = settings.ProcessingMemoryBudgetMb,
            ProcessingDiskBudgetMb = settings.ProcessingDiskBudgetMb,
            ProcessingMemoryMode = settings.ProcessingMemoryMode
        });
        // Leave the main geometry and output budget untouched. Each worker has
        // its own sparse matrices, seam topology and recursive chart scratch.
        var scratchBytes = ScratchBytes(settings);
        var available = stage == null ? plan.HeadroomBytes : Math.Min(stage.AvailableBytes, plan.HeadroomBytes);
        // Tile workers already own their caller thread. With no spare slots,
        // keep chart generation inline rather than opening another pool.
        return ResourceSizing.Workers(regions, stage?.AvailableWorkers ?? 8,
            bytesPerWorker: scratchBytes, availableBytes: available);
    }
}
