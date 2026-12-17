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
    private readonly CancellationToken cancellation;

    public FusionChunkIntegrator(Func<FusionBatchIntegrator> prepare, FusionGridReader reader, int capacity, CancellationToken cancellation,
        bool doubleBuffered = false)
    {
        this.prepare = prepare;
        this.reader = reader;
        this.cancellation = cancellation;
        this.doubleBuffered = doubleBuffered;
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
        for (var first = 0; first < count; first += integrator.Capacity)
        {
            cancellation.ThrowIfCancellationRequested();
            var length = Math.Min(integrator.Capacity, count - first);
            if (reader.Read(integrator.Cells.AsSpan(0, length)) != length)
            {
                throw new InvalidDataException("Fusion grid ranges ended before their declared cell count.");
            }

            // Each batch writes directly into its checkpoint's uncommitted tail.
            retained += integrator.Integrate(length, output.AsSpan(retained, length));
            progress?.Invoke(first + length);
        }

        cancellation.ThrowIfCancellationRequested();
        return new ArraySegment<VolumeSample>(output, 0, retained);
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
