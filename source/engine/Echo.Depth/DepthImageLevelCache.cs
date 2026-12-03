using System.Buffers;
using Echo.Imaging;

namespace Echo.Depth;

internal sealed class DepthImageLevelCache : IDisposable
{
    private readonly object gate = new();
    private readonly long idleBudget;
    private readonly Dictionary<DepthImageLevelKey, DepthImageLevel> entries = new();
    private readonly LinkedList<DepthImageLevel> idle = new();
    private long idleBytes;
    private bool disposed;

    public DepthImageLevelCache(long idleBudget)
    {
        this.idleBudget = Math.Max(0, idleBudget);
    }

    internal GrayscaleImage Rent(DepthImageLevelKey key, Func<GrayscaleImage> prepare)
    {
        DepthImageLevel entry;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!entries.TryGetValue(key, out entry!))
            {
                entry = new DepthImageLevel(key, prepare);
                entries.Add(key, entry);
            }

            if (entry.IdleNode.List != null)
            {
                idle.Remove(entry.IdleNode);
                idleBytes -= entry.Bytes;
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

    internal void Return(DepthImageLevelKey key)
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
                ArrayPool<float>.Shared.Return(entry.Image.Value.Pixels);
                return;
            }

            idle.AddFirst(entry.IdleNode);
            idleBytes += entry.Bytes;
            while (idleBytes > idleBudget && idle.Last is { } oldest)
            {
                Evict(oldest);
            }
        }
    }

    private void Evict(LinkedListNode<DepthImageLevel> node)
    {
        var entry = node.Value;
        idle.Remove(node);
        entries.Remove(entry.Key);
        idleBytes -= entry.Bytes;
        ArrayPool<float>.Shared.Return(entry.Image.Value.Pixels);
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
