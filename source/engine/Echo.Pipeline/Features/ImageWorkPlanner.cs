using Echo.Models;

namespace Echo.Pipeline.Features;

public sealed class ImageWorkPlanner : IImageWorkPlanner
{
    private readonly Echo.Resources.IProcessingResourcePlanner resources;

    public ImageWorkPlanner(Echo.Resources.IProcessingResourcePlanner resources)
    {
        this.resources = resources;
    }

    public ImageWorkPlan Features(Settings settings, IReadOnlyList<Photo> images)
    {
        var budget = Budget(settings);
        long largest = 1;
        foreach (var image in images)
        {
            if (image.Width <= 0 || image.Height <= 0)
            {
                // Missing dimensions cannot justify running several decoders at once.
                largest = Math.Max(largest, budget);
                continue;
            }

            var sourcePixels = (long)image.Width * image.Height;
            var scale = Math.Min(1.0, (double)settings.FeatureWidth / Math.Max(1, image.Width));
            var analysisPixels = (long)Math.Ceiling(image.Width * scale) * (long)Math.Ceiling(image.Height * scale);
            // Decoder storage, pooled scale-space planes, line scratch and retained descriptors.
            // This is a conservative scheduling estimate, not a process-wide memory limit.
            largest = Math.Max(largest, sourcePixels * 8 + analysisPixels * 160 + DescriptorBytes(settings));
        }

        // Point and line extraction already use two concurrent branches per image.
        var threadsPerImage = settings.DetectLines ? Math.Min(2, resources.Hardware.Processors) : 1;
        return Plan(images.Count, largest, threadsPerImage, 0, budget);
    }

    public ImageWorkPlan Sharpness(Settings settings, IReadOnlyList<Photo> images)
    {
        var budget = Budget(settings);
        const long decoderHeadroom = 16L * 1024 * 1024;
        var largest = decoderHeadroom;
        foreach (var image in images)
        {
            if (image.Width <= 0 || image.Height <= 0)
            {
                // An unknown full-resolution decode must run alone.
                largest = Math.Max(largest, budget);
                continue;
            }

            var pixels = (long)image.Width * image.Height;
            // Full source bitmap and float grayscale, possible orientation/pixel
            // copies, native decoder working storage and a small retained focus map.
            // The fixed margin covers codec overhead, not a process-wide hard cap.
            var bytes = pixels > (long.MaxValue - decoderHeadroom) / 32
                ? long.MaxValue : pixels * 32 + decoderHeadroom;
            largest = Math.Max(largest, bytes);
        }

        // More simultaneous decodes compete with the mesh's resident data and I/O.
        return Plan(Math.Min(images.Count, 4), largest, 1, 0, budget);
    }

    public ImageWorkPlan Matching(Settings settings, int pairCount)
    {
        // Include two decoded inputs, correspondence objects and verification scratch.
        var bytesPerPair = DescriptorBytes(settings) * 4 + 16L * 1024 * 1024;
        var budget = Budget(settings);
        var cacheBytes = Math.Clamp(budget / 8, 16L * 1024 * 1024, 512L * 1024 * 1024);
        return Plan(pairCount, bytesPerPair, 1, cacheBytes, budget);
    }

    private ImageWorkPlan Plan(int count, long bytesPerWorker, int threadsPerWorker, long cacheBytes, long memoryBudget)
    {
        var stage = resources.Current;
        var available = stage?.AvailableBytes ?? long.MaxValue;
        var budget = Math.Min(available, memoryBudget);
        var threads = Echo.Resources.ResourceSizing.BackgroundThreads(stage?.AvailableWorkers ?? resources.Hardware.Processors);
        var workers = Echo.Resources.ResourceSizing.Workers(count, Math.Max(1, threads / threadsPerWorker), threadsPerWorker,
            bytesPerWorker: bytesPerWorker, availableBytes: budget - cacheBytes);
        return new ImageWorkPlan(workers, bytesPerWorker, cacheBytes);
    }

    private long Budget(Settings settings)
    {
        var stage = resources.Current;
        // Standalone estimates need only the memory settings. The pipeline
        // validates the complete project before opening the stage.
        var available = stage?.AvailableBytes ?? Echo.Resources.ResourceSizing.AutomaticBytes(
            resources.Hardware.MemoryBytes, 0, settings.ProcessingMemoryBudgetMb);
        return Math.Max(1, available / 2);
    }

    private long DescriptorBytes(Settings settings)
    {
        return ((long)settings.FeatureLimit + settings.LineLimit) * 1024;
    }
}
