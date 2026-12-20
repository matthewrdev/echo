using Echo.Storage.Resources;

namespace Echo.Storage.Pages;

// One cache is shared by every paged file in a processing session. No caller can
// retain a cache page. The session owns allocation and eviction. Repeated
// accesses to one file only take its short copy lock, always last in lock order.
public sealed class PageCache : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<PageAddress, LinkedListNode<CachedPage>> pages = [];
    private readonly Dictionary<PageFile, LinkedList<CachedPage>> filePages = [];
    private readonly LinkedList<CachedPage> recent = [];
    private readonly Stack<byte[]> spareBuffers = [];
    private readonly PageFileOperations files;
    private readonly long capacity;
    private readonly int pageSize;
    private long peak;
    private long reads;
    private long writes;
    private long hits;
    private long misses;
    private long evictions;
    private long reservedMemory;

    public PageCache(long capacity, long diskLimit, int pageSize = 65536)
    {
        if (pageSize < 4096 || capacity < pageSize || diskLimit < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        this.capacity = capacity;
        files = new PageFileOperations(gate, pageSize, diskLimit);
        this.pageSize = pageSize;
    }

    public PagingStatistics Statistics
    {
        get
        {
            lock (gate)
            {
                var totalHits = hits + filePages.Keys.Sum(file => file.HotHits);
                return new((pages.Count + spareBuffers.Count) * (long)pageSize + reservedMemory, peak, reads, writes, totalHits, misses, evictions, files.ScratchBytes);
            }
        }
    }

    public long AvailableMemoryBytes
    {
        get
        {
            lock (gate)
            {
                return Math.Max(0, capacity - reservedMemory - pageSize);
            }
        }
    }

    // Read-only working sets can replace cached pages while staying inside the
    // same resident budget. Leave at least one page for ongoing file access.
    public PageMemoryReservation? TryReserveMemory(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytes);
        lock (gate)
        {
            return ReserveMemory(bytes);
        }
    }

    private PageMemoryReservation? ReserveMemory(long bytes, int transferred = 0)
    {
        // A reused buffer stays charged while reserving the remaining bytes.
        // That reservation may release the lock to flush other dirty pages.
        reservedMemory += transferred;
        var reserved = false;
        try
        {
            reserved = ReserveCapacity(bytes - transferred);
            return reserved ? new PageMemoryReservation(this, bytes) : null;
        }
        finally
        {
            if (!reserved)
            {
                reservedMemory -= transferred;
            }
        }
    }

    private bool ReserveCapacity(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytes);
        ObjectDisposedException.ThrowIf(files.IsDisposed, this);
        if (bytes > capacity - reservedMemory - pageSize)
        {
            return false;
        }

        while ((pages.Count + spareBuffers.Count) * (long)pageSize > capacity - reservedMemory - bytes)
        {
            if (bytes > capacity - reservedMemory - pageSize)
            {
                return false;
            }

            if (spareBuffers.TryPop(out _))
            {
                continue;
            }

            var oldest = AvailablePage();
            if (oldest == null)
            {
                continue;
            }

            Flush(oldest.Value);
            RemovePage(oldest);
            evictions++;
            if (bytes > capacity - reservedMemory - pageSize)
            {
                return false;
            }
        }

        reservedMemory += bytes;
        peak = Math.Max(peak, (pages.Count + spareBuffers.Count) * (long)pageSize + reservedMemory);
        return true;
    }

    // Transfer cache-owned pages to resident scratch instead of evicting a
    // byte buffer only to allocate another one of the same size. Returned idle
    // buffers remain charged to this cache and are discarded for other reserves.
    internal ResidentScratchBlock? TryRentScratchBlock(int length)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(files.IsDisposed, this);
            var capacity = Math.Max(length, pageSize);
            var charge = capacity + 128L;
            var fits = charge <= this.capacity / 4 * 3 - reservedMemory
                && charge <= this.capacity - reservedMemory - pageSize;
            if (!fits)
            {
                return null;
            }

            byte[]? buffer = null;
            var reusePage = capacity == pageSize && !spareBuffers.TryPop(out buffer);
            if (reusePage && recent.Count > 0)
            {
                var oldest = AvailablePage();
                if (oldest != null)
                {
                    Flush(oldest.Value);
                    RemovePage(oldest);
                    buffer = oldest.Value.Bytes;
                    evictions++;
                }
            }

            var reservation = ReserveMemory(charge, buffer?.Length ?? 0);
            if (reservation == null)
            {
                return null;
            }
            try
            {
                return new ResidentScratchBlock(this, buffer ?? new byte[capacity], length, reservation);
            }
            catch
            {
                reservation.Dispose();
                throw;
            }
        }
    }

    internal void ReturnScratchBlock(byte[] buffer, PageMemoryReservation reservation)
    {
        lock (gate)
        {
            reservation.Dispose();
            if (!files.IsDisposed && buffer.Length == pageSize)
            {
                spareBuffers.Push(buffer);
            }
        }
    }

    internal void ReleaseMemory(long bytes)
    {
        lock (gate)
        {
            reservedMemory -= bytes;
        }
    }

    internal PageMemoryReservation? TryReserveScratchMemory(long bytes)
    {
        lock (gate)
        {
            // Keep paging useful when several typed lists grow concurrently.
            return bytes <= capacity / 4 * 3 - reservedMemory ? ReserveMemory(bytes) : null;
        }
    }

    public int OpenHandleCount
    {
        get
        {
            lock (gate)
            {
                return files.OpenHandleCount;
            }
        }
    }

    public long HandleOpenCount
    {
        get
        {
            lock (gate)
            {
                return files.HandleOpenCount;
            }
        }
    }

    internal void Grow(PageFile file, long length)
    {
        lock (gate)
        {
            files.Grow(file, length);
        }
    }

    internal void ReserveSequentialScratch(long bytes)
    {
        lock (gate)
        {
            files.ReserveSequentialScratch(bytes);
        }
    }

    internal void ReleaseSequentialScratch(long bytes)
    {
        lock (gate)
        {
            files.ReleaseSequentialScratch(bytes);
        }
    }

    internal void RecordSequentialIo(long readBytes, long writtenBytes)
    {
        lock (gate)
        {
            reads += readBytes;
            writes += writtenBytes;
        }
    }

    internal void ReadSequential(PageFile file, long offset, Span<byte> destination)
    {
        files.ReadDirect(file, offset, destination);
        RecordSequentialIo(destination.Length, 0);
    }

    internal void Read(PageFile file, long offset, Span<byte> destination)
    {
        var position = (int)(offset % pageSize);
        if (destination.Length <= pageSize - position)
        {
            lock (file.HotGate)
            {
                if (file.FindHotPage(offset / pageSize) is { } hot)
                {
                    hot.Bytes.AsSpan(position, destination.Length).CopyTo(destination);
                    return;
                }
            }
        }

        lock (gate)
        {
            while (!destination.IsEmpty)
            {
                var page = Get(file, offset / pageSize);
                var start = (int)(offset % pageSize);
                var count = Math.Min(destination.Length, pageSize - start);
                lock (file.HotGate)
                {
                    file.Remember(page);
                    page.Bytes.AsSpan(start, count).CopyTo(destination);
                }

                destination = destination[count..];
                offset += count;
            }
        }
    }

    internal void Write(PageFile file, long offset, ReadOnlySpan<byte> source)
    {
        var position = (int)(offset % pageSize);
        if (source.Length <= pageSize - position && offset <= file.Length - source.Length)
        {
            lock (file.HotGate)
            {
                if (file.FindHotPage(offset / pageSize) is { } hot)
                {
                    source.CopyTo(hot.Bytes.AsSpan(position));
                    hot.Dirty = true;
                    return;
                }
            }
        }

        lock (gate)
        {
            files.Grow(file, checked(offset + source.Length));
            while (!source.IsEmpty)
            {
                var start = (int)(offset % pageSize);
                var count = Math.Min(source.Length, pageSize - start);
                var page = Get(file, offset / pageSize, start == 0 && count == pageSize);
                lock (file.HotGate)
                {
                    file.Remember(page);
                    source[..count].CopyTo(page.Bytes.AsSpan(start, count));
                    page.Dirty = true;
                }

                source = source[count..];
                offset += count;
            }
        }
    }

    internal void Release(PageFile file, bool discard = false)
    {
        lock (gate)
        {
            files.WaitForGrowth(file);

            // Track ownership separately from LRU order. Restarting an LRU
            // scan for each removed page is quadratic for interleaved files.
            while (filePages.TryGetValue(file, out var owned) && owned.First is { } first)
            {
                var page = first.Value;
                if (page.Busy)
                {
                    Monitor.Wait(gate);
                    continue;
                }

                if (!discard)
                {
                    Flush(page);
                }

                RemovePage(pages[page.Address]);
                if (file.RetainReleasedBuffers)
                {
                    spareBuffers.Push(page.Bytes);
                }
            }

            files.Release(file);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (files.IsDisposed)
            {
                return;
            }

            files.WaitForGrowth();

            try
            {
                while (recent.Count > 0)
                {
                    var node = AvailablePage();
                    if (node == null)
                    {
                        continue;
                    }

                    Flush(node.Value);
                    RemovePage(node);
                }
            }
            finally
            {
                foreach (var page in recent)
                {
                    Detach(page);
                }

                recent.Clear();
                pages.Clear();
                filePages.Clear();
                spareBuffers.Clear();
                files.Dispose();
            }
        }
    }

    private CachedPage Get(PageFile file, long index, bool overwrite = false)
    {
        ObjectDisposedException.ThrowIf(files.IsDisposed, this);
        var address = new PageAddress(file, index);
        // A page remains charged and unevictable while its disk operation runs.
        // Waiters retry the lookup because an eviction may remove it on completion.
        while (pages.TryGetValue(address, out var pending) && pending.Value.Busy)
        {
            Monitor.Wait(gate);
            ObjectDisposedException.ThrowIf(files.IsDisposed, this);
        }

        if (pages.TryGetValue(address, out var existing))
        {
            hits++;
            recent.Remove(existing);
            recent.AddFirst(existing);
            return existing.Value;
        }

        misses++;
        byte[] bytes;
        if (spareBuffers.TryPop(out var spare))
        {
            bytes = spare;
            Array.Clear(bytes);
        }
        else if ((pages.Count + 1L) * pageSize > capacity - reservedMemory)
        {
            var oldest = AvailablePage();
            if (oldest == null)
            {
                return Get(file, index, overwrite);
            }

            Flush(oldest.Value);
            RemovePage(oldest);
            bytes = oldest.Value.Bytes;
            Array.Clear(bytes);
            evictions++;
        }
        else
        {
            bytes = new byte[pageSize];
        }

        // Another reader may have loaded this address while eviction waited on
        // disk. Return our reclaimed storage before retrying its published page.
        if (pages.ContainsKey(address))
        {
            spareBuffers.Push(bytes);
            return Get(file, index, overwrite);
        }

        var offset = index * pageSize;
        var count = overwrite ? 0 : (int)Math.Min(pageSize, Math.Max(0, file.MaterializedLength - offset));
        var page = new CachedPage { Address = address, Bytes = bytes };
        pages.Add(address, recent.AddFirst(page));
        if (!filePages.TryGetValue(file, out var owned))
        {
            owned = new LinkedList<CachedPage>();
            filePages.Add(file, owned);
        }

        page.FileNode = owned.AddLast(page);
        peak = Math.Max(peak, (pages.Count + spareBuffers.Count) * (long)pageSize + reservedMemory);
        if (count > 0)
        {
            try
            {
                files.Transfer(page, offset, count, write: false);
                reads += count;
            }
            catch
            {
                RemovePage(pages[address]);
                throw;
            }
        }

        return page;
    }

    private void RemovePage(LinkedListNode<CachedPage> node)
    {
        var page = node.Value;
        Detach(page);
        pages.Remove(page.Address);
        recent.Remove(node);
        var owned = filePages[page.Address.File];
        owned.Remove(page.FileNode!);
        page.FileNode = null;
        if (owned.Count == 0)
        {
            filePages.Remove(page.Address.File);
        }
    }

    private LinkedListNode<CachedPage>? AvailablePage()
    {
        while (true)
        {
            var node = recent.Last;
            while (node != null && node.Value.Busy)
            {
                node = node.Previous;
            }

            if (node != null || recent.Count == 0)
            {
                return node;
            }

            Monitor.Wait(gate);
        }
    }

    // Drain active copies before inspecting dirty state, releasing the session
    // lock for disk I/O, or recycling a discarded temporary page.
    private void Detach(CachedPage page)
    {
        var file = page.Address.File;
        lock (file.HotGate)
        {
            hits += file.Forget(page);
        }
    }

    private void Flush(CachedPage page)
    {
        Detach(page);
        if (!page.Dirty)
        {
            return;
        }

        var offset = page.Address.Index * pageSize;
        var count = (int)Math.Min(pageSize, page.Address.File.Length - offset);
        files.Transfer(page, offset, count, write: true);
        page.Address.File.RecordWrite(offset + count);
        writes += count;
        page.Dirty = false;
    }
}
