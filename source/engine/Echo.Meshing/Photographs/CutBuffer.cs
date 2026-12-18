using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Photographs;

// Graph traversal performs several random reads per arc. Keep array indexing
// direct for in-memory cuts and retain the caller's paging policy otherwise.
internal sealed class CutBuffer<T> where T : unmanaged
{
    private T[]? values;
    private readonly IList<T>? pages;

    public CutBuffer(int count, WorkBuffers? work, RecordCodec<T> codec, CancellationToken cancellation)
    {
        if (work == null)
        {
            values = new T[count];
        }
        else
        {
            pages = work.Filled(count, default, codec, cancellation);
        }
    }

    public int Count => values?.Length ?? pages!.Count;

    public T this[int index]
    {
        get => values != null ? values[index] : pages![index];
        set
        {
            if (values != null)
            {
                values[index] = value;
            }
            else
            {
                pages![index] = value;
            }
        }
    }

    public void EnsureCount(int count)
    {
        if (values != null)
        {
            Array.Resize(ref values, Math.Max(count, values.Length * 2));
            return;
        }

        while (pages!.Count < count)
        {
            pages.Add(default);
        }
    }

    public void Fill(int count, T value) => RecordListOperations.Fill(values ?? pages!, count, value);

    public void CopyTo(CutBuffer<T> destination, int count)
    {
        if (values != null && destination.values != null)
        {
            values.AsSpan(0, count).CopyTo(destination.values);
            return;
        }

        RecordListOperations.Copy(values ?? pages!, destination.values ?? destination.pages!, count);
    }
}
