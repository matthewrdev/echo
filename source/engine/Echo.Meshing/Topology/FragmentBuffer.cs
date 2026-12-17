using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Topology;

// Indexed scratch for the three ordered fragment passes. Direct arrays avoid
// per-corner page lookups when the entire workspace has been admitted.
internal readonly struct FragmentBuffer<T> where T : unmanaged
{
    private readonly T[]? values;
    private readonly IList<T>? pages;

    public FragmentBuffer(int count, WorkBuffers? work, RecordCodec<T> codec, CancellationToken cancellation, T initial = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (work != null)
        {
            pages = work.Filled(count, initial, codec, cancellation);
            return;
        }

        values = new T[count];
        if (!EqualityComparer<T>.Default.Equals(initial, default))
        {
            values.AsSpan().Fill(initial);
        }
    }

    public T this[int index]
    {
        get => values != null ? values[index] : pages![index];
        set
        {
            if (values == null)
            {
                pages![index] = value;
            }
            else
            {
                values[index] = value;
            }
        }
    }
}
