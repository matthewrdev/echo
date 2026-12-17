namespace Echo.Depth;

public sealed record DepthExecutionPlan(
    int ConcurrentImages,
    int WorkersPerImage,
    long EstimatedBytesPerImage,
    long MemoryBudgetBytes)
{
    public bool LargeBatches
    {
        get; init;
    }

    public long DecodedImageCacheBytes =>
        Math.Clamp(MemoryBudgetBytes - EstimatedBytesPerImage * ConcurrentImages, 0,
            Math.Min(4L * 1024 * 1024 * 1024, MemoryBudgetBytes / 8));
}
