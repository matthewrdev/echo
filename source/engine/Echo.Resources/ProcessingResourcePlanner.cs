using Echo.Models;

namespace Echo.Resources;

public sealed class ProcessingResourcePlanner : IProcessingResourcePlanner
{
    private readonly AsyncLocal<ResourceSession?> current = new();

    public ProcessingResourcePlanner(IEnumerable<IHardwareProbe>? probes = null)
    {
        Hardware = probes?.Select(probe => probe.Read()).FirstOrDefault(value => value != null)
            ?? ResourceSizing.Host();
    }

    public ResourceHardware Hardware
    {
        get;
    }
    public ResourceSession? Current => current.Value;

    public ResourceSession BeginStage(ProcessingResourcePlan plan, string stage, Action<string, double, string>? measure = null,
        IWorkPacing? pacing = null, int maximumWorkers = int.MaxValue)
    {
        var previous = current.Value;
        var session = new ResourceSession(plan, Hardware, stage, measure, pacing, maximumWorkers, () => current.Value = previous);
        current.Value = session;
        return session;
    }

    public ProcessingResourcePlan PlanMobile(int fusionMegabytes)
    {
        // The mobile preset is an upper bound. Leave space for capture,
        // the viewer and other apps even on devices with unified memory.
        var requested = Math.Clamp(fusionMegabytes, 64, 512) * 1048576L;
        var memory = Math.Clamp(Hardware.MemoryBytes / 4, 256L << 20, requested * 4);
        return new ProcessingResourcePlan(memory, Math.Min(memory / 8, 64L << 20), 4L << 30,
            memory / 4, ProcessingMemoryMode.Paged, 0);
    }

    public long ScratchBudget(string directory, long configuredBytes)
    {
        try
        {
            var path = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
            var drive = DriveInfo.GetDrives()
                .Where(item => path.StartsWith(item.Name.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .MaxBy(item => item.Name.Length);
            if (drive == null)
            {
                return configuredBytes;
            }

            var free = drive.AvailableFreeSpace;
            var budget = ResourceSizing.ScratchBudget(configuredBytes, free);
            Current?.Measure("Scratch disk budget", budget, "bytes");
            return budget;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return configuredBytes;
        }
    }

    public ProcessingMemoryTracker CreateTracker() => new();

    public ProcessingResourcePlan Plan(Settings settings)
    {
        settings.Validate();
        var available = Hardware.MemoryBytes;
        var memory = settings.ProcessingMemoryBudgetMb == 0
            ? AutomaticMemoryBudget.ResolveBytes(available)
            : settings.ProcessingMemoryBudgetMb * 1024L * 1024;
        return new ProcessingResourcePlan(memory, Math.Max(8 * 1024 * 1024, memory / 8),
            settings.ProcessingDiskBudgetMb * 1024L * 1024, Math.Max(64 * 1024 * 1024, memory / 8), settings.ProcessingMemoryMode, settings.DepthMemoryBudgetMb);
    }

    public ProcessingResourcePlan PlanStage(ProcessingResourcePlan resources, string stage)
    {
        if (stage != "mesh" || resources.Mode != ProcessingMemoryMode.Paged)
        {
            return resources;
        }

        // Mesh topology and collapse candidates are the working set, not just
        // an I/O cache. Keep half the run budget available to them, leaving
        // the existing headroom and the remainder for native/managed work.
        return resources with
        {
            CacheBytes = resources.MemoryBytes / 2
        };
    }
}
