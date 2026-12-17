using System.Buffers;
using Echo.Models;

namespace Echo.Fusion;

internal sealed class FusionChunkIntegrator : IDisposable
{
    private readonly Func<FusionBatchIntegrator> prepare;
    private FusionBatchIntegrator? integrator;
    private readonly FusionGridReader reader;
    private VolumeSample[]? output;
    private VolumeSample[]? alternate;
    private readonly bool doubleBuffered;
    private readonly bool prepareAhead;
    private Grid[]? extra;
    private readonly CancellationToken cancellation;

    public FusionChunkIntegrator(Func<FusionBatchIntegrator> prepare, FusionGridReader reader, int capacity, CancellationToken cancellation,
        bool doubleBuffered = false, bool prepareAhead = false)
    {
        this.prepare = prepare;
        this.reader = reader;
        this.cancellation = cancellation;
        this.doubleBuffered = doubleBuffered;
        this.prepareAhead = prepareAhead;
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
    }

    public int Capacity
    {
        get;
    }

    public ArraySegment<VolumeSample> Integrate(int count, Action<int>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        integrator ??= prepare();
        if (doubleBuffered)
        {
            var previous = output;
            output = alternate;
            alternate = previous;
        }

        output ??= ArrayPool<VolumeSample>.Shared.Rent(Capacity);
        var retained = 0;
        var current = integrator.Cells;
        if (prepareAhead && count > integrator.Capacity)
        {
            extra ??= GC.AllocateUninitializedArray<Grid>(integrator.Capacity);
        }

        var next = extra;
        Task<FusionBounds>? pending = null;
        try
        {
            for (var first = 0; first < count; first += integrator.Capacity)
            {
                cancellation.ThrowIfCancellationRequested();
                var length = Math.Min(integrator.Capacity, count - first);
                var bounds = pending == null ? Prepare(current, length) : pending.GetAwaiter().GetResult();
                pending = null;
                var following = Math.Min(integrator.Capacity, count - first - length);
                if (next != null && following > 0)
                {
                    // Only the producer advances the reader. Keep the current cells
                    // intact until GPU readback or CPU fallback has completed.
                    var buffer = next;
                    pending = Task.Run(() => Prepare(buffer, following), cancellation);
                }

                retained += integrator.Integrate(current, length, output.AsSpan(retained, length), bounds);
                progress?.Invoke(first + length);
                if (next != null)
                {
                    var previous = current;
                    current = next;
                    next = previous;
                }
            }
        }
        finally
        {
            if (pending != null)
            {
                ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            }
        }

        cancellation.ThrowIfCancellationRequested();
        return new ArraySegment<VolumeSample>(output, 0, retained);
    }

    private FusionBounds Prepare(Grid[] cells, int count)
    {
        cancellation.ThrowIfCancellationRequested();
        var batch = cells.AsSpan(0, count);
        if (reader.Read(batch) != count)
        {
            throw new InvalidDataException("Fusion grid ranges ended before their declared cell count.");
        }

        return integrator!.Measure(batch);
    }

    public void Skip(int count) => reader.Skip(count);

    public void Dispose()
    {
        integrator?.Dispose();
        if (output != null)
        {
            ArrayPool<VolumeSample>.Shared.Return(output);
            output = null;
        }

        if (alternate != null)
        {
            ArrayPool<VolumeSample>.Shared.Return(alternate);
            alternate = null;
        }
    }
}
