using System.Diagnostics;
using Echo.Models;

namespace Echo.Simplification;

internal sealed class ParallelCollapseProgress
{
    private readonly object gate = new();
    private readonly Action<OperationProgress>? publish;
    private readonly long[] examined;
    private int workers;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private int finished;

    public ParallelCollapseProgress(int regions, Action<OperationProgress>? publish)
    {
        examined = new long[regions];
        this.publish = publish;
    }

    public void Start()
    {
        lock (gate)
        {
            workers++;
        }
    }

    public void Report(int region, OperationProgress update)
    {
        lock (gate)
        {
            if (update.Operation == "Collapse edges")
            {
                examined[region] = update.Completed ?? 0;
            }

            if (clock.ElapsedMilliseconds >= 250)
            {
                Publish();
            }
        }
    }

    public void Complete()
    {
        lock (gate)
        {
            workers--;
            finished++;
            Publish();
        }
    }

    private void Publish()
    {
        var candidates = 0L;
        for (var index = 0; index < examined.Length; index++)
        {
            candidates += examined[index];
        }
        publish?.Invoke(new OperationProgress("Parallel edge collapse",
            $"Simplifying {examined.Length} independent regions with {workers} active CPU workers: {finished} regions complete; {candidates:N0} candidates examined.",
            candidates, null, "candidates"));
        clock.Restart();
    }
}
