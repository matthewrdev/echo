using System.Runtime.InteropServices;

namespace Echo.Simplification;

// Most vertex fans are small. Keep insertion order even when a high-valence
// vertex needs a hash index. Both buffers are reused across collapses.
internal sealed class LocalSet<T> where T : struct, IEquatable<T>
{
    private const int LinearLimit = 16;
    private readonly List<T> items = new(LinearLimit);
    private HashSet<T>? index;

    public ReadOnlySpan<T> Items => CollectionsMarshal.AsSpan(items);

    public bool Contains(T value) => items.Count <= LinearLimit ? Items.Contains(value) : index!.Contains(value);

    public bool Add(T value)
    {
        if (items.Count == LinearLimit)
        {
            index ??= [];
            if (index.Count == 0)
            {
                foreach (var item in items)
                {
                    index.Add(item);
                }
            }
        }

        var duplicate = items.Count < LinearLimit ? Items.Contains(value) : !index!.Add(value);
        if (duplicate)
        {
            return false;
        }

        items.Add(value);
        return true;
    }

    public void Clear()
    {
        items.Clear();
        index?.Clear();
    }
}
