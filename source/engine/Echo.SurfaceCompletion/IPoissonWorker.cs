using Echo.Resources;
using Echo.Storage.Resources;

namespace Echo.SurfaceCompletion;

public interface IPoissonWorker
{
    void Execute(string input, string output, int depth, CancellationToken cancellation,
        Action<string>? progress = null, ProcessingMemoryTracker? memory = null);
}
