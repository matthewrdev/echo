using SkiaSharp;

namespace Echo.Texturing;

/// <summary>A byte-bounded cache scoped to one sequential bake over immutable source photographs.</summary>
public sealed class TexturePhotographCache : IDisposable
{
    private readonly long capacity;
    private readonly Dictionary<string, SKBitmap> images = new(StringComparer.Ordinal);
    private readonly LinkedList<string> order = new();
    private readonly HashSet<string> leased = new(StringComparer.Ordinal);
    private long bytes;

    public TexturePhotographCache(long capacity)
    {
        this.capacity = Math.Max(0, capacity);
    }

    public TexturePhotographLease Acquire(string path)
    {
        if (!leased.Add(path))
        {
            throw new InvalidOperationException("A photograph is already leased by this bake.");
        }

        try
        {
            if (images.TryGetValue(path, out var cached))
            {
                order.Remove(path);
                order.AddLast(path);
                return new TexturePhotographLease(cached, () => leased.Remove(path));
            }

            var bitmap = SKBitmap.Decode(path) ?? throw new InvalidDataException($"Cannot decode photograph: {path}");
            var size = (long)bitmap.RowBytes * bitmap.Height;
            while (bytes + size > capacity && order.First != null)
            {
                var victim = order.First.Value;
                if (leased.Contains(victim))
                {
                    break;
                }

                order.RemoveFirst();
                var old = images[victim];
                images.Remove(victim);
                bytes -= (long)old.RowBytes * old.Height;
                old.Dispose();
            }

            if (bytes + size <= capacity)
            {
                images.Add(path, bitmap);
                order.AddLast(path);
                bytes += size;
                return new TexturePhotographLease(bitmap, () => leased.Remove(path));
            }

            return new TexturePhotographLease(bitmap, () =>
            {
                leased.Remove(path);
                bitmap.Dispose();
            });
        }
        catch
        {
            leased.Remove(path);
            throw;
        }
    }

    public void Dispose()
    {
        if (leased.Count != 0)
        {
            throw new InvalidOperationException("Release photograph leases before disposing the bake cache.");
        }

        foreach (var bitmap in images.Values)
        {
            bitmap.Dispose();
        }

        images.Clear();
        order.Clear();
        bytes = 0;
    }
}
