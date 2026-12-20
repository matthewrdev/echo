using Echo.Models;
using Microsoft.Win32.SafeHandles;

namespace Echo.Storage.Pages;

// The cache gate protects both scratch reservations and handle ownership.
// Grow and Transfer drop it only while the native handle is pinned for I/O.
internal sealed class PageFileOperations : IDisposable
{
    private readonly PageHandlePool handles = new();
    private readonly HashSet<PageFile> growing = [];
    private readonly object gate;
    private readonly int pageSize;
    private readonly long diskLimit;

    public PageFileOperations(object gate,
        int pageSize,
        long diskLimit)
    {
        this.gate = gate;
        this.pageSize = pageSize;
        this.diskLimit = diskLimit;
    }

    public int OpenHandleCount => handles.Count;
    public long HandleOpenCount => handles.OpenCount;
    public bool IsDisposed
    {
        get; private set;
    }
    public long ScratchBytes
    {
        get; private set;
    }

    public void ReserveSequentialScratch(long bytes)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, typeof(PageCache));
        if (diskLimit != 0 && bytes > diskLimit - ScratchBytes)
        {
            throw new EchoException("Processing scratch-disk budget exceeded. Saved results are safe. Increase ProcessingDiskBudgetMb and resume.", 5);
        }

        ScratchBytes = checked(ScratchBytes + bytes);
    }

    public void ReleaseSequentialScratch(long bytes)
    {
        ScratchBytes -= bytes;
    }

    public void WaitForGrowth(PageFile? file = null)
    {
        while (file == null ? growing.Count > 0 : growing.Contains(file))
        {
            Monitor.Wait(gate);
        }
    }

    public void Release(PageFile file) => handles.Release(file);

    public void Dispose()
    {
        handles.Dispose();
        IsDisposed = true;
    }

    // Handle bookkeeping stays under the cache lock. Disk I/O pins the native
    // handle before releasing that lock, so eviction cannot close an active fd.
    private SafeFileHandle Handle(PageFile file)
    {
        if (!Monitor.IsEntered(gate))
        {
            throw new InvalidOperationException("Paged file handles require the cache lock.");
        }

        ObjectDisposedException.ThrowIf(IsDisposed, typeof(PageCache));
        return handles.Get(file);
    }

    public void Grow(PageFile file, long length)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, typeof(PageCache));
        while (growing.Contains(file))
        {
            Monitor.Wait(gate);
            ObjectDisposedException.ThrowIf(IsDisposed, typeof(PageCache));
        }

        if (length <= file.Length)
        {
            return;
        }

        length = checked((length + pageSize - 1) / pageSize * pageSize);
        var growth = length - file.Length;
        if (file.Writable && diskLimit != 0 && growth > diskLimit - ScratchBytes)
        {
            throw new EchoException("Paging scratch-disk budget exceeded. Completed checkpoints are retained; increase ProcessingDiskBudgetMb and resume.", 5);
        }

        var handle = Handle(file);
        var pinned = false;
        handle.DangerousAddRef(ref pinned);
        growing.Add(file);
        if (file.Writable)
        {
            ScratchBytes += growth;
        }

        var succeeded = false;
        Monitor.Exit(gate);
        try
        {
            file.SetLength(handle, length);
            succeeded = true;
        }
        finally
        {
            if (pinned)
            {
                handle.DangerousRelease();
            }

            Monitor.Enter(gate);
            growing.Remove(file);
            if (succeeded)
            {
                file.RecordLength(length);
            }
            else if (file.Writable)
            {
                ScratchBytes -= growth;
            }

            Monitor.PulseAll(gate);
        }
    }

    public void Transfer(CachedPage page, long offset, int count, bool write)
    {
        var file = page.Address.File;
        var handle = Handle(file);
        var pinned = false;
        handle.DangerousAddRef(ref pinned);
        page.Busy = true;
        Monitor.Exit(gate);
        try
        {
            if (write)
            {
                file.Write(handle, offset, page.Bytes.AsSpan(0, count));
            }
            else
            {
                file.Read(handle, offset, page.Bytes.AsSpan(0, count));
            }
        }
        finally
        {
            if (pinned)
            {
                handle.DangerousRelease();
            }

            Monitor.Enter(gate);
            page.Busy = false;
            Monitor.PulseAll(gate);
        }
    }

    // Sequential scans of immutable artifacts can fill caller-owned blocks
    // without displacing cache pages that are still in use.
    public void ReadDirect(PageFile file, long offset, Span<byte> destination)
    {
        var pinned = false;
        SafeFileHandle handle;
        lock (gate)
        {
            handle = Handle(file);
            handle.DangerousAddRef(ref pinned);
        }

        try
        {
            file.Read(handle, offset, destination);
        }
        finally
        {
            if (pinned)
            {
                handle.DangerousRelease();
            }
        }
    }
}
