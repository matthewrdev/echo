using Echo.Models;

namespace Echo.Telemetry;

// Owned by an execution session. Dispose only after its workers have joined,
// flushing the final partial batches before the stage trace is saved.
public sealed class PerformanceBatchRecorder : IDisposable
{
    private readonly PerformanceTraceSession session;
    private readonly PerformanceStatisticKey key;
    private readonly ThreadLocal<PerformanceBatchAccumulator> workers = new(() => new PerformanceBatchAccumulator(), trackAllValues: true);
    private bool disposed;

    internal PerformanceBatchRecorder(PerformanceTraceSession session, PerformanceStatisticKey key)
    {
        this.session = session;
        this.key = key;
    }

    public void Measurement(string name, double value, string unit = "items")
        => workers.Value!.Measurement(name, value, unit);

    public void Record(double milliseconds, long items, double gpuMilliseconds, PerformanceStatus status = PerformanceStatus.Completed)
    {
        var worker = workers.Value!;
        worker.Record(milliseconds, items, gpuMilliseconds, status);
        if (worker.Statistic.Count >= 256)
        {
            Flush(worker);
        }
    }

    private void Flush(PerformanceBatchAccumulator worker)
    {
        if (worker.Statistic.Count > 0)
        {
            session.Merge(key, worker);
            worker.Reset();
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        foreach (var worker in workers.Values)
        {
            Flush(worker);
        }

        workers.Dispose();
    }
}
