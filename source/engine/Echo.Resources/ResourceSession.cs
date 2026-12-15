using Echo.Models;

namespace Echo.Resources;

/// <summary>One stage's shared admission ledger. ExecutionContext carries the same ledger into parallel jobs.</summary>
public sealed class ResourceSession : IDisposable
{
    private readonly object gate = new();
    private readonly Action<string, double, string>? measure;
    private readonly IWorkPacing? pacing;
    private readonly int maximumWorkers;
    private Action? restore;
    private long hostBytes;
    private long deviceBytes;
    private int threads;

    internal ResourceSession(ProcessingResourcePlan plan, ResourceHardware hardware, string stage,
        Action<string, double, string>? measure, IWorkPacing? pacing, int maximumWorkers, Action restore)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWorkers);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(plan.WorkingBytes);
        Plan = plan;
        Hardware = hardware;
        this.measure = measure;
        this.pacing = pacing;
        this.maximumWorkers = Math.Min(maximumWorkers, hardware.Processors);
        this.restore = restore;
        AcceleratorBytes = ResourceSizing.AcceleratorBudget(hardware, plan.WorkingBytes, stage);
        Measure("Working memory", plan.WorkingBytes, "bytes");
        Measure("Page cache budget", plan.CacheBytes, "bytes");
        Measure("Accelerator budget", AcceleratorBytes, "bytes");
        Measure("Maximum buffer", hardware.MaximumBufferBytes, "bytes");
        Measure("CPU capacity", WorkerLimit, "threads");
        Measure("Performance cores", hardware.PerformanceCores, "cores");
        Measure("Efficiency cores", hardware.EfficiencyCores, "cores");
        Measure("Unified memory", hardware.UnifiedMemory ? 1 : 0, "flag");
    }

    public ProcessingResourcePlan Plan
    {
        get;
    }
    public ResourceHardware Hardware
    {
        get;
    }
    public long AcceleratorBytes
    {
        get;
    }
    public bool UnderPressure
    {
        get
        {
            var memory = GC.GetGCMemoryInfo();
            return memory.HighMemoryLoadThresholdBytes > 0 && memory.MemoryLoadBytes >= memory.HighMemoryLoadThresholdBytes;
        }
    }

    public int WorkerLimit
    {
        get
        {
            var limit = pacing?.LimitWorkers(maximumWorkers) ?? maximumWorkers;
            return UnderPressure ? Math.Max(1, limit / 2) : limit;
        }
    }

    public int AvailableWorkers => Math.Max(0, WorkerLimit - Volatile.Read(ref threads));

    public long AvailableBytes
    {
        get
        {
            lock (gate)
            {
                return Plan.WorkingBytes - hostBytes - (Hardware.UnifiedMemory ? deviceBytes : 0);
            }
        }
    }

    public long AvailableAcceleratorBytes
    {
        get
        {
            lock (gate)
            {
                var available = AcceleratorBytes - deviceBytes;
                return Hardware.UnifiedMemory ? Math.Min(available, AvailableBytes) : available;
            }
        }
    }

    public void Measure(string name, double value, string unit) => measure?.Invoke(name, value, unit);

    public ResourceLease Acquire(ResourceRequest request, CancellationToken cancellation)
    {
        var lease = TryAcquire(request, cancellation);
        if (lease == null)
        {
            Measure(request.Operation + " admission denied", request.FixedBytesPerWorker, "bytes");
            throw new EchoException($"Insufficient processing resources for {request.Operation}. Available memory {AvailableBytes:N0} bytes, CPU threads {AvailableWorkers}.", 5);
        }

        return lease;
    }

    // Some streaming jobs can complete serially even when their conservative
    // peak estimate is larger than the working set. Account for that separately
    // from hard requests so the caller never mistakes an estimate for a grant.
    public ResourceLease Schedule(string operation, long items, long estimatedBytes, int maximum,
        CancellationToken cancellation, int threadsPerWorker = 1, long sharedBytes = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sharedBytes);
        var available = Math.Max(0, AvailableBytes - sharedBytes);
        if (estimatedBytes > available)
        {
            Measure(operation + " serial estimate exceeds budget", estimatedBytes, "bytes");
            maximum = 1;
        }

        return Acquire(new ResourceRequest(operation, Math.Max(1, items), Math.Min(estimatedBytes, available),
            maximum, Math.Min(WorkerLimit, threadsPerWorker), SharedBytes: sharedBytes), cancellation);
    }

    public ResourceLease? TryAcquire(ResourceRequest request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        ResourceAllocation allocation;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(restore == null, this);
            allocation = ResourceSizing.Plan(request, AvailableWorkers, AvailableBytes);
            if (allocation.Workers == 0)
            {
                return null;
            }

            threads += allocation.Threads;
            hostBytes += allocation.Bytes;
        }

        var lease = new ResourceLease(this, allocation);
        try
        {
            Measure(request.Operation + " workers", allocation.Workers, "workers");
            Measure(request.Operation + " scratch", allocation.Bytes, "bytes");
            if (request.MaximumBatch > 1)
            {
                Measure(request.Operation + " batch", allocation.BatchSize, "items");
            }

            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    internal void Release(ResourceAllocation allocation)
    {
        lock (gate)
        {
            threads -= allocation.Threads;
            hostBytes -= allocation.Bytes;
        }
    }

    public bool TryReserveAccelerator(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(restore == null, this);
            if (bytes > AvailableAcceleratorBytes)
            {
                return false;
            }

            deviceBytes += bytes;
            return true;
        }
    }

    public void ReleaseAccelerator(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        lock (gate)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes, deviceBytes);
            deviceBytes -= bytes;
        }
    }

    public void Dispose() => Interlocked.Exchange(ref restore, null)?.Invoke();
}
