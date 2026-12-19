using Echo.Models;
using Echo.Compute;
using Echo.Telemetry;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Projects;

namespace Echo.Depth;

public sealed class DepthEstimator : IDepthEstimator
{
    private readonly IRasterImageService rasterImageService;
    private readonly DepthLevelEstimator levels;
    private readonly IPerformanceTrace? trace;

    public DepthEstimator(IRasterImageService rasterImageService, IEnumerable<IDepthCostAccelerator> accelerators, IComputeService? compute = null, IPerformanceTrace? trace = null, IWorkPacing? pacing = null)
    {
        this.rasterImageService = rasterImageService;
        levels = new DepthLevelEstimator(accelerators.ToArray(), compute, trace, pacing);
        this.trace = trace;
    }

    /// <summary>Estimates one camera depth map with coarse-to-fine hypothesis search and support filtering.</summary>
    public DepthMap Estimate(IProjectPaths store,
        ProjectData project,
        ReconstructionScene scene,
        CameraPose camera,
        CancellationToken cancellation,
        int maxWorkers = 0,
        Action<string>? progress = null,
        Action<DepthLevelMetrics>? metrics = null,
        Action<ProcessingExecution>? execution = null,
        SubjectDistancePlan? subjectDistance = null,
        DepthDecodedImageCache? decodedImages = null,
        SemanticMap? skySemantics = null,
        DepthSceneEvidence? sceneEvidence = null,
        bool largeBatches = false)
    {
        trace?.Operation(new OperationProgress("Depth range and neighbours", "Planning depth search"));
        var photo = FindPhoto(project.Images, camera.ImageId);
        subjectDistance ??= SubjectDistancePlanner.Estimate(project, scene, cancellation);
        var range = SubjectDistanceFilter.Limit(DepthRangeEstimator.Estimate(project, scene, photo, camera, cancellation, subjectDistance.MaximumDistance, sceneEvidence), subjectDistance);
        progress?.Invoke($"Depth range {range.Near:F2}–{range.Far:F2} ({range.Source}, {range.SampleCount:N0} scene samples; metres when georeferenced)");
        if (range.RejectedObservations > 0)
        {
            progress?.Invoke($"Depth range excluded {range.RejectedObservations:N0} sparse points with missing cameras, invalid geometry or less than 0.5° triangulation parallax");
        }

        if (range.SubjectDistanceRejectedObservations > 0)
        {
            progress?.Invoke($"Subject distance excluded {range.SubjectDistanceRejectedObservations:N0} distant sparse observations before depth range selection.");
        }

        if (range.OutsideSubjectRange)
        {
            progress?.Invoke("Explicit near/far bounds lie beyond the subject distance limit; retaining the photo with an empty depth map.");
            var emptyWidth = Math.Min(photo.Width, project.Settings.DepthWidth);
            var emptyHeight = Math.Max(1, (int)Math.Round(photo.Height * (double)emptyWidth / photo.Width));
            return new DepthMap
            {
                ImageId = photo.Id,
                Width = emptyWidth,
                Height = emptyHeight,
                Depth = new float[checked(emptyWidth * emptyHeight)],
                Confidence = new float[checked(emptyWidth * emptyHeight)]
            };
        }

        var coverage = new DepthCoverageGrid(scene, photo, camera, range, cancellation, sceneEvidence);
        CameraPose[] selected = [];
        var maximumNeighbours = DepthNeighbourSelector.MaximumNeighbours(project.Settings.DepthNeighbours, scene.Cameras.Count);
        using var sources = new DepthSourceImages(rasterImageService, store, maximumNeighbours + 1, decodedImages);
        DepthMap? prior = null;
        var width = Math.Min(160, project.Settings.DepthWidth);
        var levelCount = 1;
        for (var levelWidth = width; levelWidth < project.Settings.DepthWidth; levelWidth = Math.Min(levelWidth * 2, project.Settings.DepthWidth))
        {
            levelCount++;
        }

        var level = 0;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var label = $"level {++level}/{levelCount}, {width}px";
            trace?.Operation(new OperationProgress($"Depth neighbours {width}px", "Selecting overlapping photographs"));
            selected = DepthNeighbourSelector.Select(project, scene, camera, range, project.Settings.DepthNeighbours,
                cancellation, prior, selected, coverage);
            var neighbours = selected.Select(other => new DepthNeighbour(other, FindPhoto(project.Images, other.ImageId),
                CameraGeometry.Transpose(other.Rotation))).ToArray();
            progress?.Invoke($"{label}: overlap-selected {selected.Length}/{maximumNeighbours} neighbours: {string.Join(", ", neighbours.Select(item => item.Photo.Name))}");
            progress?.Invoke($"{label}: loading reference and neighbouring images");
            try
            {
                prior = levels.Estimate(project, photo, camera, neighbours, range, width, prior, sources, maxWorkers, cancellation, label, progress, metrics, execution,
                    width == project.Settings.DepthWidth && project.Settings.DepthSuppressSky ? skySemantics : null, largeBatches);
            }
            finally
            {
                // Every row worker has finished before the level returns or
                // throws. Only then may another image reuse these grayscale arrays.
                sources.ReleaseLevel();
            }

            if (width == project.Settings.DepthWidth)
            {
                SubjectDistanceFilter.Apply(prior, subjectDistance, cancellation);
                return prior;
            }

            width = Math.Min(width * 2, project.Settings.DepthWidth);
        }
    }

    private Photo FindPhoto(List<Photo> photos, string imageId)
    {
        Photo? found = null;
        foreach (var photo in photos)
        {
            if (photo.Id != imageId)
            {
                continue;
            }

            if (found != null)
            {
                throw new EchoException($"Duplicate photograph ID: {imageId}.", 5);
            }

            found = photo;
        }

        return found ?? throw new EchoException($"Missing photograph: {imageId}.", 5);
    }
}
