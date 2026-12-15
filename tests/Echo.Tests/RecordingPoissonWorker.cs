using Echo.Resources;
using Echo.Storage.Resources;
using Echo.SurfaceCompletion;

namespace Echo.Tests;

public sealed class RecordingPoissonWorker : IPoissonWorker
{
    private readonly Func<int, Exception?> failure;

    public RecordingPoissonWorker(Func<int, Exception?> failure)
    {
        this.failure = failure;
    }

    public List<int> Depths { get; } = [];

    public void Execute(string input, string output, int depth, CancellationToken cancellation,
        Action<string>? progress = null, ProcessingMemoryTracker? memory = null)
    {
        Depths.Add(depth);
        if (failure(depth) is { } error)
        {
            throw error;
        }
    }
}
