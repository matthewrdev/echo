using Echo.Depth;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Resources;

namespace Echo.Pipeline.DepthEstimation;

internal static class DepthSearchPlanning
{
    // Keep the project order for checkpoint publication, even if bundle adjustment
    // registered cameras in a different order. Use the final rectified photos.
    public static IReadOnlyList<Photo> AlignedPhotos(IReadOnlyList<Photo> images, ReconstructionScene scene)
    {
        var ids = scene.Cameras.Select(camera => camera.ImageId).ToHashSet(StringComparer.Ordinal);
        var aligned = images.Where(photo => ids.Contains(photo.Id)).ToArray();
        if (ids.Count != scene.Cameras.Count || aligned.Length != ids.Count)
        {
            throw new InvalidDataException("Alignment must identify one enabled photograph for each camera.");
        }

        return aligned;
    }

    public static DepthSearchWindow? TryCreate(RunContext context, ReconstructionScene scene,
        IReadOnlyList<Photo> aligned, DepthExecutionPlan plan,
        Func<CameraPose, SemanticMap, List<ProcessingExecution>, CancellationToken, DepthMap> estimate)
    {
        var settings = context.ProcessingProject.Settings;
        var useMetal = OperatingSystem.IsMacOS() && settings.ComputeBackend != ComputeBackend.Cpu
            && settings.DepthBackend is "auto" or "metal";
        var usesMasks = settings.DepthSuppressSky && settings.SemanticMode != SemanticMode.Off;
        var fresh = usesMasks && useMetal && !Directory.Exists(context.Store.PathFor("artifacts/depth-image"));
        if (!fresh)
        {
            return null;
        }

        if (context.Allocation is not { UnderPressure: false } resources || context.Work is not { } work)
        {
            return null;
        }

        // Leave the four three-thread photo slots and their scratch available to classification.
        var workers = Math.Min(plan.ConcurrentImages, (resources.AvailableWorkers - 12) / plan.WorkersPerImage);
        var bytes = plan.DecodedImageCacheBytes + workers * plan.EstimatedBytesPerImage;
        if (workers < 1 || bytes + (2L << 30) > resources.AvailableBytes)
        {
            return null;
        }

        // Reserve space for both full-resolution float planes until publication.
        long outputBytes = 0;
        foreach (var photo in aligned)
        {
            if (photo.Width <= 0 || photo.Height <= 0)
            {
                return null;
            }

            var width = Math.Min(settings.DepthWidth, photo.Width);
            var height = Math.Ceiling(photo.Height * (double)width / photo.Width);
            outputBytes += checked((long)height * width * 2 * sizeof(float) + 4096);
        }

        if (outputBytes <= 0 || outputBytes > plan.MemoryBudgetBytes - bytes)
        {
            return null;
        }

        var reservation = work.TryReserveMemory(outputBytes);
        if (reservation == null)
        {
            return null;
        }

        ResourceLease? lease = null;
        try
        {
            var request = new ResourceRequest("Overlapped stereo", workers, plan.EstimatedBytesPerImage,
                workers, plan.WorkersPerImage, SharedBytes: plan.DecodedImageCacheBytes);
            lease = resources.TryAcquire(request, context.Cancellation);
            if (lease == null)
            {
                reservation.Dispose();
                return null;
            }

            return new DepthSearchWindow(context, scene, lease, reservation, estimate);
        }
        catch
        {
            lease?.Dispose();
            reservation.Dispose();
            throw;
        }
    }
}
