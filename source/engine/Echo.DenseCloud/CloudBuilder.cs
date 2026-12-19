using Echo.Compute;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Models;
using Echo.Projects;
using SkiaSharp;

namespace Echo.DenseCloud;

public sealed class CloudBuilder : ICloudBuilder
{
    private readonly IRasterImageService rasterImageService;
    private readonly ICloudExecutionPlanner executionPlanner;
    private readonly IComputeService? compute;
    private readonly IWorkPacing? pacing;

    public CloudBuilder(IRasterImageService rasterImageService, ICloudExecutionPlanner executionPlanner, IComputeService? compute = null, IWorkPacing? pacing = null)
    {
        this.pacing = pacing;
        this.rasterImageService = rasterImageService;
        this.executionPlanner = executionPlanner;
        this.compute = compute;
    }

    /// <summary>Unprojects depth samples, checks cross-view support and builds coloured points with source provenance.</summary>
    public DenseCloudData Build(IProjectPaths store,
        ProjectData project,
        ReconstructionScene scene,
        IReadOnlyList<DepthMap> maps,
        CancellationToken cancellation,
        Action<DenseCloudProgress>? progress = null,
        Action<DenseCloudReport>? preview = null, IList<DenseSample>? samples = null, Func<bool>? previewRequested = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var photos = new Dictionary<string, Photo>(project.Images.Count, StringComparer.Ordinal);
        foreach (var photo in project.Images)
        {
            photos.Add(photo.Id, photo);
        }

        var cameras = new Dictionary<string, CameraPose>(scene.Cameras.Count, StringComparer.Ordinal);
        foreach (var camera in scene.Cameras)
        {
            cameras.Add(camera.ImageId, camera);
        }

        var views = new DepthView[maps.Count];
        var cloud = new DenseCloudData { Samples = samples ?? [] };
        cloud.ImageIds.EnsureCapacity(maps.Count);
        var totalRows = 0;
        var maximumWidth = 1;
        var maximumHeight = 1;
        for (var index = 0; index < maps.Count; index++)
        {
            var map = maps[index];
            views[index] = new DepthView(photos[map.ImageId], cameras[map.ImageId], map);
            cloud.ImageIds.Add(map.ImageId);
            totalRows += map.Height;
            maximumWidth = Math.Max(maximumWidth, map.Width);
            maximumHeight = Math.Max(maximumHeight, map.Height);
        }

        var neighbours = new DepthView[views.Length][];
        for (var index = 0; index < views.Length; index++)
        {
            neighbours[index] = CloudNeighbourSelector.Select(views, index, project.Settings.CloudNeighbours);
        }

        using var supportWorkspace = new CloudSupportWorkspace(compute, project.Settings, views);
        var plan = executionPlanner.Plan(project.Settings, maximumWidth, maximumHeight);
        var rowScratch = plan.MaximumScratchBytes / plan.Workers;
        var resources = compute?.Resources;
        var colourBytes = (long)maximumWidth * maximumHeight * sizeof(uint);
        var available = resources?.AvailableBytes ?? Echo.Resources.ResourceSizing.AvailableHostBytes();
        var roomForColours = colourBytes <= available - plan.MaximumScratchBytes;
        var prefetch = pacing == null && views.Length > 1 && roomForColours && plan.Workers >= 3;
        using var lease = resources?.Schedule("Dense cloud", maximumHeight, rowScratch, plan.Workers, cancellation,
            sharedBytes: prefetch ? colourBytes : 0);
        var workers = lease?.Allocation.Workers ?? plan.Workers;
        prefetch &= workers >= 3;
        // Use one of the admitted workers for the next photograph. Only its
        // resized colours survive decoding, alongside the current row batches.
        plan = plan with
        {
            Workers = prefetch ? workers - 1 : workers
        };
        resources?.Measure("Cloud batch", plan.RowsPerBatch, "rows");

        var batches = new CloudRowBatch[plan.Workers];
        var previewSamples = preview == null ? null : new CloudPreviewSampler();
        var status = new CloudBuildProgress(views.Length, totalRows, progress, preview,
            cloud => previewSamples!.Report(cloud), previewRequested);
        var options = new ParallelOptions { MaxDegreeOfParallelism = plan.Workers, CancellationToken = cancellation };
        Task<RasterPixels>? next = null;
        try
        {
            for (var slot = 0; slot < batches.Length; slot++)
            {
                batches[slot] = new CloudRowBatch(maximumWidth * plan.RowsPerBatch, maximumWidth);
            }

            if (views.Length > 0)
            {
                supportWorkspace.Begin(views[0], neighbours[0], cancellation);
            }

            for (var index = 0; index < views.Length; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var view = views[index];
                var colours = next == null ? ReadColours(view) : next.GetAwaiter().GetResult();
                next = null;
                var support = supportWorkspace.Complete(cancellation);
                if (index + 1 < views.Length)
                {
                    var following = views[index + 1];
                    if (prefetch)
                    {
                        next = Task.Run(() => ReadColours(following), cancellation);
                    }

                    supportWorkspace.Begin(following, neighbours[index + 1], cancellation);
                }

                CloudRowProcessor.ProcessImage(view, neighbours[index], index, colours.Pixels, project.Settings, plan, batches, cloud, status, options, previewSamples, support, pacing);
            }
        }
        finally
        {
            if (next != null)
            {
                // Drain an outstanding decode without hiding the original failure.
                ((Task)next).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            }

            foreach (var batch in batches)
            {
                batch?.Dispose();
            }
        }

        if (cloud.Samples.Count < 30)
        {
            throw new EchoException("Fewer than 30 depth samples agree between views. Inspect alignment and depth before meshing.", 5);
        }

        return cloud;

        RasterPixels ReadColours(DepthView view)
        {
            var photo = photos[view.Map.ImageId];
            using var original = SKBitmap.Decode(store.PathFor(photo.Source));
            var colours = rasterImageService.ResizePixels(original, view.Map.Width);
            if (colours.Width != view.Map.Width || colours.Height != view.Map.Height)
            {
                throw new EchoException($"Depth-map dimensions do not match the source photograph: {photo.Name}.", 5);
            }

            return colours;
        }
    }
}
