namespace Echo.Fusion;

internal static class FusionGridPlanning
{
    public static FusionGridPlanningOptions Resolve(FusionResourcePlan resources, int pointCount, Echo.Resources.ResourceSession? stage = null)
    {
        // Account for hash-table slack, sorting arrays, point input, and up to
        // eight sequential merge readers per worker. Do not scale with the cloud.
        var memory = Math.Min(resources.MemoryBudgetBytes / 4, stage?.AvailableBytes ?? long.MaxValue);
        var workers = Echo.Resources.ResourceSizing.Workers(pointCount, stage?.AvailableWorkers ?? int.MaxValue,
            minimumItems: 32768, bytesPerWorker: 4L << 20, availableBytes: memory);
        var capacity = Math.Max(1024, Echo.Resources.ResourceSizing.Batch(pointCount,
            memory / workers - 1024 * 1024, 96, 262144));
        return new FusionGridPlanningOptions(workers, capacity);
    }
}
