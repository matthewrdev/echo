using System.Buffers;

namespace Echo.Simplification;

// Stack storage covers ordinary fans. A larger rental survives until this
// reduction finishes so repeated high-valence edits do not churn the pool.
internal ref struct FanBuffer<T> where T : unmanaged
{
    private Span<T> buffer;
    private T[]? rental;
    private int count;

    public FanBuffer(Span<T> initial)
    {
        buffer = initial;
    }

    public readonly ReadOnlySpan<T> Items => buffer[..count];

    public void Clear() => count = 0;

    public void Add(scoped in T item)
    {
        if (count == buffer.Length)
        {
            var larger = ArrayPool<T>.Shared.Rent(Math.Max(4, checked(count * 2)));
            buffer.CopyTo(larger);
            if (rental != null)
            {
                ArrayPool<T>.Shared.Return(rental);
            }

            rental = larger;
            buffer = larger;
        }

        buffer[count++] = item;
    }

    public void Dispose()
    {
        if (rental != null)
        {
            ArrayPool<T>.Shared.Return(rental);
            rental = null;
        }

        buffer = default;
        count = 0;
    }
}
