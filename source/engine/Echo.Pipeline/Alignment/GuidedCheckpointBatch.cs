using System.Diagnostics;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Alignment;

internal sealed class GuidedCheckpointBatch : IDisposable
{
    private readonly PendingCheckpoint[] pending;

    public GuidedCheckpointBatch(int count)
    {
        pending = Enumerable.Range(0, count).Select(_ => new PendingCheckpoint()).ToArray();
    }

    public PendingCheckpoint this[int index] => pending[index];

    public void Publish(RunContext context, int workers)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = context.Cancellation };
        var start = Stopwatch.GetTimestamp();
        var files = new List<Action>();
        foreach (var item in pending)
        {
            var count = item.Files?.Count ?? 0;
            for (var index = 0; index < count; index++)
            {
                var slot = index;
                files.Add(() => item.Flush(slot));
            }
        }

        if (files.Count > 0)
        {
            try
            {
                Parallel.For(0, files.Count, options, index => files[index]());
            }
            catch (AggregateException error) when (error.InnerExceptions.All(inner => inner is IOException))
            {
                // A full disk can fail many writes at once. Keep the original I/O error for the caller.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error.InnerExceptions[0]);
            }

            context.Trace.Measurement("Guided durable flush", Stopwatch.GetElapsedTime(start).TotalMilliseconds, "ms");
            context.Trace.Measurement("Guided files flushed", files.Count, "files");
        }

        start = Stopwatch.GetTimestamp();
        foreach (var item in pending)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            item.Commit();
        }

        context.Trace.Measurement("Guided checkpoint publication", Stopwatch.GetElapsedTime(start).TotalMilliseconds, "ms");
    }

    public void Dispose()
    {
        foreach (var item in pending)
        {
            item.Dispose();
        }
    }
}
