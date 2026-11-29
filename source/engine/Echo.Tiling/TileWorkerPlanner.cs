namespace Echo.Tiling;

internal static class TileWorkerPlanner
{
    public static int Count(TileBuildOptions? options, int faces, int vertices, int tiles)
    {
        if (options == null)
        {
            return 1;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaximumWorkers, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MemoryBudgetBytes, 1);
        // Conservative allowance for patches, quadrics, queues, adjacency and remaps.
        // Paging still enforces the shared cache budget inside each worker.
        var bytesPerWorker = Math.Max(64L * 1024 * 1024, faces * 1024L + vertices * 64L);
        var memoryWorkers = Math.Max(1, options.MemoryBudgetBytes / bytesPerWorker);
        return (int)Math.Min(Math.Min(options.MaximumWorkers, Environment.ProcessorCount), Math.Min(tiles, memoryWorkers));
    }
}
