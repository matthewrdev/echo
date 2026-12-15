using Echo.Models;

namespace Echo.Resources;

public static class ResourceSizing
{
    public static ResourceHardware Host() => new(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
        Environment.ProcessorCount, 0, 0, 0, int.MaxValue, true);

    public static int Processors() => Environment.ProcessorCount;

    public static int BackgroundThreads(int processors) => Math.Max(1, processors - 2);

    public static long AvailableHostBytes() => Math.Max(0, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetTotalMemory(false));

    public static int Workers(long items, int maximum = int.MaxValue, int threadsPerWorker = 1,
        int minimumItems = 1, long bytesPerWorker = 0, long availableBytes = long.MaxValue)
    {
        var request = new ResourceRequest("CPU", Math.Max(1, items), bytesPerWorker, Math.Max(1, maximum),
            threadsPerWorker, MinimumItemsPerWorker: minimumItems);
        // Standalone and paged algorithms can run one serial job even when the
        // estimate exceeds RAM. Hard reservations use Plan directly.
        return Math.Max(1, Plan(request, Processors(), Math.Max(0, availableBytes)).Workers);
    }

    public static int Batch(long items, long budget, int bytesPerItem, int maximum)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytesPerItem);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        return (int)Math.Max(0, Math.Min(Math.Min(items, maximum), budget / bytesPerItem));
    }

    public static ResourceAllocation Plan(ResourceRequest request, int processors, long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(request.Items);
        ArgumentOutOfRangeException.ThrowIfNegative(request.FixedBytesPerWorker);
        ArgumentOutOfRangeException.ThrowIfNegative(request.BytesPerItem);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.MaximumWorkers);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.MaximumBatch);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.MinimumItemsPerWorker);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.ThreadsPerWorker);
        ArgumentOutOfRangeException.ThrowIfNegative(request.SharedBytes);
        if (bytes < request.SharedBytes)
        {
            return default;
        }

        bytes -= request.SharedBytes;
        var unavailable = request.Items == 0 || bytes < request.FixedBytesPerWorker || processors < request.ThreadsPerWorker;
        if (unavailable)
        {
            return default;
        }

        var useful = 1 + (request.Items - 1) / request.MinimumItemsPerWorker;
        var workers = (int)Math.Min(useful, Math.Min(request.MaximumWorkers, processors / request.ThreadsPerWorker));
        if (request.BytesPerItem > bytes - request.FixedBytesPerWorker)
        {
            return default;
        }

        var minimum = request.FixedBytesPerWorker + request.BytesPerItem;
        if (minimum > 0)
        {
            workers = (int)Math.Min(workers, bytes / minimum);
        }

        var items = 1 + (request.Items - 1) / workers;
        var batch = request.BytesPerItem == 0 ? (int)Math.Min(items, request.MaximumBatch)
            : Batch(items, bytes / workers - request.FixedBytesPerWorker, request.BytesPerItem, request.MaximumBatch);
        var reserved = request.SharedBytes + workers * (request.FixedBytesPerWorker + (long)batch * request.BytesPerItem);
        return new ResourceAllocation(workers, batch, workers * request.ThreadsPerWorker, reserved);
    }

    public static AcceleratorPlacement Place(long residentBytes, long largestRecord, long available,
        long bufferLimit, bool banked, bool tiled)
    {
        if (residentBytes <= 0 || available <= 0)
        {
            return new AcceleratorPlacement(tiled ? AcceleratorMode.Tiled : AcceleratorMode.Cpu, "No resident capacity");
        }

        if (residentBytes <= available && residentBytes <= bufferLimit)
        {
            return new AcceleratorPlacement(AcceleratorMode.Resident, "Fits one buffer");
        }

        var canBank = banked && largestRecord <= bufferLimit && residentBytes <= available;
        if (canBank)
        {
            return new AcceleratorPlacement(AcceleratorMode.Banked, "Multiple buffers required");
        }

        var reason = residentBytes > available ? "Working set exceeds budget" : "Buffer limit exceeded";
        return new AcceleratorPlacement(tiled ? AcceleratorMode.Tiled : AcceleratorMode.Cpu, reason);
    }

    public static long AcceleratorBudget(ResourceHardware hardware, long workingBytes, string stage)
    {
        // Reserve host space for staging, native images and output. Dedicated
        // device storage does not compete with the host working set.
        var device = hardware.AcceleratorBytes > 0 ? hardware.AcceleratorBytes : workingBytes;
        var host = stage switch
        {
            "fusion" or "mesh" => workingBytes / 4,
            "matching" or "texture" => workingBytes / 2,
            _ => workingBytes - workingBytes / 3
        };
        return Math.Max(4, Math.Min(device, hardware.UnifiedMemory ? workingBytes - host : workingBytes));
    }

    public static long ScratchBudget(long configuredBytes, long freeBytes)
    {
        if (freeBytes <= 0)
        {
            // Zero means unlimited to the paging layer.
            return 1;
        }

        // Keep a margin for saved artifacts sharing the scratch volume.
        var usable = freeBytes - freeBytes / 16;
        return configuredBytes > 0 ? Math.Min(usable, configuredBytes) : usable;
    }

    public static long AutomaticBytes(long available, long parent, int configuredMegabytes)
    {
        var bytes = configuredMegabytes > 0 ? configuredMegabytes * 1048576L
            : parent > 0 ? parent : AutomaticMemoryBudget.ResolveBytes(available);
        return parent > 0 ? Math.Min(bytes, parent) : bytes;
    }
}
