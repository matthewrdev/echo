using Microsoft.Win32.SafeHandles;

namespace Echo.Storage.Pages;

internal sealed class PageHandlePool : IDisposable
{
    private const int Capacity = 32;
    private readonly Dictionary<PageFile, LinkedListNode<CachedFileHandle>> handles = [];
    private readonly LinkedList<CachedFileHandle> recentHandles = [];

    public int Count => handles.Count;
    public long OpenCount
    {
        get; private set;
    }

    public SafeFileHandle Get(PageFile file)
    {
        if (handles.TryGetValue(file, out var existing))
        {
            recentHandles.Remove(existing);
            recentHandles.AddFirst(existing);
            return existing.Value.Handle;
        }

        if (handles.Count == Capacity)
        {
            var oldest = recentHandles.Last!;
            oldest.Value.Handle.Dispose();
            handles.Remove(oldest.Value.File);
            recentHandles.RemoveLast();
        }

        var opened = file.Open();
        handles.Add(file, recentHandles.AddFirst(new CachedFileHandle(file, opened)));
        OpenCount++;
        return opened;
    }

    public void Release(PageFile file)
    {
        if (handles.Remove(file, out var handle))
        {
            recentHandles.Remove(handle);
            handle.Value.Handle.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var handle in recentHandles)
        {
            handle.Handle.Dispose();
        }

        recentHandles.Clear();
        handles.Clear();
    }
}
