using Echo.Storage.Artifacts;

namespace Echo.Mobile;

public sealed class MobilePagingFactory : IMobilePagingFactory
{
    private readonly IBulkArtifactStore artifacts;

    public MobilePagingFactory(IBulkArtifactStore artifacts)
    {
        this.artifacts = artifacts;
    }

    public MobilePagingSession Open(string directory)
    {
        // One shared cache bounds resident pages across every dense stage.
        // Native image/compute allocations are separate from this cache budget.
        return new MobilePagingSession(artifacts.OpenSession(64L * 1024 * 1024, 4L * 1024 * 1024 * 1024), directory);
    }
}
