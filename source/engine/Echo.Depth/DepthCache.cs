using System.Diagnostics.CodeAnalysis;

namespace Echo.Depth;

internal sealed class DepthCache<TKey, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TValue> : IDisposable where TKey : notnull
{
    private readonly object gate = new();
    private readonly long idleBudget;
    private readonly Dictionary<TKey, DepthCacheEntry<TKey, TValue>> entries = new();
    private readonly LinkedList<DepthCacheEntry<TKey, TValue>> idle = new();
    private readonly Func<TValue, long> size;
    private readonly Action<TValue> release;
    private long idleBytes;
    private bool disposed;

    public DepthCache(long idleBudget, Func<TValue, long> size, Action<TValue> release)
    {
        this.size = size;
        this.release = release;
        this.idleBudget = Math.Max(0, idleBudget);
    }

    internal TValue Rent(TKey key, Func<TValue> prepare)
    {
        DepthCacheEntry<TKey, TValue> entry;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!entries.TryGetValue(key, out entry!))
            {
                entry = new DepthCacheEntry<TKey, TValue>(key, prepare);
                entries.Add(key, entry);
            }

            if (entry.IdleNode.List != null)
            {
                idle.Remove(entry.IdleNode);
                idleBytes -= size(entry.Image.Value);
            }

            entry.Users++;
        }

        try
        {
            return entry.Image.Value;
        }
        catch
        {
            Return(key);
            throw;
        }
    }

    internal void Return(TKey key)
    {
        lock (gate)
        {
            var entry = entries[key];
            if (--entry.Users != 0)
            {
                return;
            }

            if (!entry.Image.IsValueCreated)
            {
                entries.Remove(key);
                return;
            }

            if (disposed)
            {
                entries.Remove(key);
                release(entry.Image.Value);
                return;
            }

            idle.AddFirst(entry.IdleNode);
            idleBytes += size(entry.Image.Value);
            while (idleBytes > idleBudget && idle.Last is { } oldest)
            {
                Evict(oldest);
            }
        }
    }

    private void Evict(LinkedListNode<DepthCacheEntry<TKey, TValue>> node)
    {
        var entry = node.Value;
        idle.Remove(node);
        entries.Remove(entry.Key);
        idleBytes -= size(entry.Image.Value);
        release(entry.Image.Value);
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            while (idle.Last is { } oldest)
            {
                Evict(oldest);
            }
        }
    }
}
