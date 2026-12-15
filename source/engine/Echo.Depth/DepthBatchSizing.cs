namespace Echo.Depth;

internal static class DepthBatchSizing
{
    public static int Rows(int columns, int maximumPlanes, int rows = int.MaxValue, int workers = 1,
        long maximumBufferBytes = int.MaxValue)
    {
        // Fit one cost per hypothesis, leaving a share of the image for each worker.
        var samples = Echo.Resources.ResourceSizing.Batch(SampleLimit(maximumPlanes),
            maximumBufferBytes, checked(maximumPlanes * sizeof(float)), SampleLimit(maximumPlanes));
        var share = 1 + (Math.Max(1, rows) - 1) / Math.Max(1, workers);
        return Math.Clamp(samples / Math.Max(1, columns), 1, share);
    }

    public static long WorkerBytes(int maximumWidth, int maximumPlanes, int refinementPlanes)
    {
        // A smaller pyramid level can fit more rows than the largest level.
        // Include pool rounding, both sample lists, packed uploads and native
        // input/output storage. A single wide row remains the minimum unit.
        var capacity = Math.Max(maximumWidth, SampleLimit(maximumPlanes));
        return capacity * (24L * maximumPlanes + 16L * refinementPlanes + 1024);
    }

    private static int SampleLimit(int maximumPlanes) => Math.Min(16384, Math.Max(1, 1048576 / maximumPlanes));
}
