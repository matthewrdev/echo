using System.Buffers;
using System.Collections;
using System.Runtime.CompilerServices;

namespace Echo.Storage.Resources;

/// <summary>A scoped, fixed-size buffer whose logical length excludes unused pooled capacity.</summary>
public sealed class PooledBuffer<T> : IList<T>, IReadOnlyList<T>, IDisposable
{
    private T[]? items;

    public PooledBuffer(int count, T value = default!)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Count = count;
        items = ArrayPool<T>.Shared.Rent(count);
        items.AsSpan(0, count).Fill(value);
    }

    public int Count
    {
        get;
    }
    public bool IsReadOnly => false;

    public Span<T> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(items == null, this);
            return items.AsSpan(0, Count);
        }
    }

    public T this[int index]
    {
        get => Span[index];
        set => Span[index] = value;
    }

    public int IndexOf(T item)
    {
        var values = Span;
        var comparer = EqualityComparer<T>.Default;
        for (var index = 0; index < values.Length; index++)
        {
            if (comparer.Equals(values[index], item))
            {
                return index;
            }
        }

        return -1;
    }

    public bool Contains(T item) => IndexOf(item) >= 0;
    public void CopyTo(T[] array, int arrayIndex) => Span.CopyTo(array.AsSpan(arrayIndex));

    public IEnumerator<T> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public void Add(T item) => throw new NotSupportedException("The buffer has a fixed length.");
    public void Clear() => throw new NotSupportedException("The buffer has a fixed length.");
    public void Insert(int index, T item) => throw new NotSupportedException("The buffer has a fixed length.");
    public bool Remove(T item) => throw new NotSupportedException("The buffer has a fixed length.");
    public void RemoveAt(int index) => throw new NotSupportedException("The buffer has a fixed length.");

    public void Dispose()
    {
        if (items != null)
        {
            ArrayPool<T>.Shared.Return(items, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
            items = null;
        }
    }
}
