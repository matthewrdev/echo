using System.Runtime.CompilerServices;
using Echo.Models;

namespace Echo.DenseCloud;

public sealed class CloudExecutionPlanner : ICloudExecutionPlanner
{
    private readonly Echo.Resources.IProcessingResourcePlanner? planner;

    public CloudExecutionPlanner(Echo.Resources.IProcessingResourcePlanner? planner = null)
    {
        this.planner = planner;
    }

    public CloudExecutionPlan Plan(Settings settings, int width, int height)
    {
        var stage = planner?.Current;
        var scratchBudget = stage == null ? 64L << 20 : stage.AvailableBytes / 8;
        var limit = stage?.AvailableWorkers ?? Echo.Resources.ResourceSizing.Processors();
        var requestedWorkers = settings.CloudWorkerThreads > 0 ? Math.Min(limit, settings.CloudWorkerThreads) : Echo.Resources.ResourceSizing.BackgroundThreads(limit);
        // Allow for ArrayPool's power-of-two bucket rounding. This bounds worker
        // scratch; source depth maps and the final cloud have separate lifetimes.
        var rowBytes = Math.Max(1, width) * (long)Unsafe.SizeOf<DenseSample>() * 2;
        // Each worker reuses one source row. Paged range transfers rent a 64 KiB codec buffer.
        var fixedBytes = Math.Max(1, width) * (long)sizeof(float) + 65536;
        var workers = Echo.Resources.ResourceSizing.Workers(height, requestedWorkers,
            bytesPerWorker: rowBytes + fixedBytes, availableBytes: scratchBudget);
        var rows = (int)Math.Min(settings.CloudBatchRows, Math.Max(1, (scratchBudget / workers - fixedBytes) / rowBytes));
        workers = Math.Min(workers, Math.Max(1, (height + rows - 1) / rows));
        return new CloudExecutionPlan(workers, rows, workers * (rows * rowBytes + fixedBytes));
    }
}
