using Echo.Storage.Artifacts;

namespace Echo.Mobile;

public sealed class MobilePagingFactory : IMobilePagingFactory
{
    private readonly IBulkArtifactStore artifacts;

    private readonly Echo.Resources.IProcessingResourcePlanner? planner;

    public MobilePagingFactory(IBulkArtifactStore artifacts, Echo.Resources.IProcessingResourcePlanner? planner = null)
    {
        this.artifacts = artifacts;
        this.planner = planner;
    }

    public MobilePagingSession Open(string directory)
    {
        // One shared cache bounds resident pages across every dense stage.
        // Native image/compute allocations are separate from this cache budget.
        var stage = planner?.Current;
        var cache = stage?.Plan.CacheBytes ?? 64L << 20;
        var disk = stage?.Plan.DiskBytes ?? 4L << 30;
        var budget = planner?.ScratchBudget(directory, disk) ?? disk;
        return new MobilePagingSession(artifacts.OpenSession(cache, budget), directory, stage);
    }
}
