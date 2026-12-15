using Echo.Resources;
using Echo.Models;
using Echo.Storage.Resources;
using Echo.SurfaceCompletion;

namespace Echo.Mobile;

public sealed class MobilePoissonWorker : IPoissonWorker
{
    private readonly IPoissonWorker worker;

    public MobilePoissonWorker(IPoissonWorker worker)
    {
        this.worker = worker;
    }

    public void Execute(string input, string output, int depth, CancellationToken cancellation,
        Action<string>? progress = null, ProcessingMemoryTracker? memory = null)
    {
        for (var attemptDepth = depth; ; attemptDepth--)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                worker.Execute(input, output, attemptDepth, cancellation, progress, memory);
                return;
            }
            catch (EchoException error) when (attemptDepth > 5 && error.Message.Contains("Edge not set:", StringComparison.Ordinal))
            {
                // Degenerate adaptive cells can fail extraction. Retry the same
                // observations on a coarser grid; never publish a partial mesh.
                progress?.Invoke($"Retrying surface completion at octree depth {attemptDepth - 1} after an extraction failure.");
            }
        }
    }
}
