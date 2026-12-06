using Echo.Models;

namespace Echo.Fusion;

// Each slot retains its integration buffer until the corresponding checkpoint
// has committed. Integration remains serial; only persistence overlaps it.
internal sealed class FusionChunkPipeline : IDisposable
{
    private readonly IFusionChunkStore store;
    private readonly Queue<Task> pending = new();

    public FusionChunkPipeline(IFusionChunkStore store)
    {
        this.store = store;
    }

    public IEnumerable<VolumeSample> ReadOrBuild(long first, int count, Func<IList<VolumeSample>> build)
    {
        if (pending.Count == 2)
        {
            pending.Dequeue().GetAwaiter().GetResult();
        }

        var ready = new TaskCompletionSource<IEnumerable<VolumeSample>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saving = Task.Run(() =>
        {
            try
            {
                var result = store.ReadOrBuild(first, count, () =>
                {
                    var samples = build();
                    ready.SetResult(samples);
                    return samples;
                });
                // Reused checkpoints never invoke the integration callback.
                ready.TrySetResult(result);
            }
            catch (Exception error)
            {
                ready.TrySetException(error);
                throw;
            }
        });
        pending.Enqueue(saving);
        return ready.Task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        // Always join every writer, including after cancellation or failure,
        // before the caller returns pooled buffers or publishes the volume.
        try
        {
            Task.WhenAll(pending).GetAwaiter().GetResult();
        }
        finally
        {
            pending.Clear();
        }
    }
}
