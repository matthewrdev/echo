using Echo.Models;
using Echo.Projects;
using Echo.Resources;
using Echo.Storage.Artifacts;
using Echo.Storage.Resources;
using Echo.Telemetry;

namespace Echo.Pipeline.Runs;

internal sealed class RunResourceSession
{
    private readonly object resourceGate = new();
    private readonly IBulkArtifactStore bulk;
    private readonly IProcessingResourcePlanner planner;
    private readonly IProjectPaths store;
    private readonly ProcessingResourcePlan runPlan;
    private readonly ProcessingMemoryTracker memory;
    private readonly ProcessingTelemetryTracker telemetry;
    private readonly string runId;
    private BulkDataSession? data;
    private WorkBuffers? work;
    private string? scratchDirectory;
    private long diskReadBytes;
    private long diskWrittenBytes;
    private long pageEvictions;
    private long cachePeakBytes;

    public RunResourceSession(IProjectPaths store, string runId, IBulkArtifactStore bulk,
        IProcessingResourcePlanner planner, ProcessingResourcePlan plan, ProcessingMemoryTracker memory,
        ProcessingTelemetryTracker telemetry)
    {
        this.store = store;
        this.runId = runId;
        this.bulk = bulk;
        this.planner = planner;
        this.memory = memory;
        this.telemetry = telemetry;
        runPlan = plan;
        Plan = plan;
    }

    public ProcessingResourcePlan Plan
    {
        get; private set;
    }

    public bool Paged => Plan.Mode == ProcessingMemoryMode.Paged;
    public BulkDataSession Data
    {
        get
        {
            lock (resourceGate)
            {
                return data ??= bulk.OpenSession(Plan.CacheBytes, planner.ScratchBudget(store.Root, Plan.DiskBytes));
            }
        }
    }

    public WorkBuffers? Work
    {
        get
        {
            lock (resourceGate)
            {
                return Paged ? work ??= new WorkBuffers(Data, ScratchDirectory, resources: planner.Current) : null;
            }
        }
    }

    public string ScratchDirectory
    {
        get
        {
            lock (resourceGate)
            {
                if (scratchDirectory == null)
                {
                    scratchDirectory = store.PathFor($"work/paging-{runId}-{Guid.NewGuid():N}");
                    Directory.CreateDirectory(scratchDirectory);
                }

                return scratchDirectory;
            }
        }
    }

    public void Prepare(string stage)
    {
        lock (resourceGate)
        {
            ReleaseBuffers();
            Plan = planner.PlanStage(runPlan, stage);
        }
    }

    public void Release()
    {
        lock (resourceGate)
        {
            ReleaseBuffers();
        }
    }

    private void ReleaseBuffers()
    {
        work = null;
        if (data != null)
        {
            data.Dispose();
            var final = data.Statistics;
            diskReadBytes += final.ReadBytes;
            diskWrittenBytes += final.WrittenBytes;
            pageEvictions += final.Evictions;
            cachePeakBytes = Math.Max(cachePeakBytes, final.PeakResidentBytes);
            data = null;
        }

        if (scratchDirectory != null)
        {
            Directory.Delete(scratchDirectory, true);
            scratchDirectory = null;
        }
    }

    public ResourceProgress Measure()
    {
        var usage = memory.Sample();
        var paging = data?.Statistics;
        return new ResourceProgress
        {
            Processor = telemetry.Sample(memory.ProcessIds()),
            WorkingSetBytes = usage.ResidentBytes,
            PeakWorkingSetBytes = usage.PeakBytes,
            ManagedBytes = usage.ManagedBytes,
            MemoryBudgetBytes = Plan.MemoryBytes,
            CacheResidentBytes = paging?.ResidentBytes ?? 0,
            CachePeakBytes = Math.Max(cachePeakBytes, paging?.PeakResidentBytes ?? 0),
            DiskReadBytes = diskReadBytes + (paging?.ReadBytes ?? 0),
            DiskWrittenBytes = diskWrittenBytes + (paging?.WrittenBytes ?? 0),
            PageEvictions = pageEvictions + (paging?.Evictions ?? 0),
            ScratchBytes = paging?.ScratchBytes ?? 0
        };
    }
}
