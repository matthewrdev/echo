using Echo.Depth;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;

namespace Echo.Pipeline.DepthEstimation;

public sealed class DepthRangePreviewService : IDepthRangePreviewService
{
    private readonly IJsonCodec json;

    public DepthRangePreviewService(IJsonCodec json)
    {
        this.json = json;
    }

    public DepthRangePreview Estimate(IProjectStore store, string runId, Settings? settings, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var current = store.Load();
        RunData run;
        try
        {
            run = store.GetRun(runId);
        }
        catch (EchoException) when (runId == "latest")
        {
            return new DepthRangePreview { UnavailableReason = "Run alignment to estimate the per-photo depth ranges." };
        }

        if (!run.Artifacts.TryGetValue("alignment", out var alignment))
        {
            return new DepthRangePreview { AlignmentRunId = run.Id, UnavailableReason = "This run has no completed alignment yet." };
        }

        // Use the exact images and camera reconstruction that produced this alignment.
        // The settings draft is applied only to this in-memory snapshot.
        var project = run.Snapshot;
        project.Settings = settings ?? current.Settings;
        project.Settings.Validate();
        var scene = json.Read<ReconstructionScene>(store.PathFor(alignment + "/scene.json"));
        var photos = project.Images.Where(photo => photo.Enabled).ToDictionary(photo => photo.Id, StringComparer.Ordinal);
        var cameras = scene.Cameras.Where(camera => photos.ContainsKey(camera.ImageId)).ToArray();
        if (cameras.Length == 0)
        {
            return new DepthRangePreview { AlignmentRunId = run.Id, UnavailableReason = "No enabled photos have aligned cameras." };
        }

        var subject = SubjectDistancePlanner.Estimate(project, scene, cancellation);
        var evidence = new DepthSceneEvidence(scene, cancellation);
        var ranges = new List<DepthSearchRange>(cameras.Length);
        foreach (var camera in cameras)
        {
            cancellation.ThrowIfCancellationRequested();
            var range = DepthRangeEstimator.Estimate(project, scene, photos[camera.ImageId], camera,
                cancellation, subject.MaximumDistance, evidence);
            ranges.Add(SubjectDistanceFilter.Limit(range, subject));
        }

        return new DepthRangePreview
        {
            AlignmentRunId = run.Id,
            IsMetric = scene.Origin != null,
            ImageCount = ranges.Count,
            NearMinimum = ranges.Min(range => range.Near),
            NearMaximum = ranges.Max(range => range.Near),
            FarMinimum = ranges.Min(range => range.Far),
            FarMaximum = ranges.Max(range => range.Far),
            SubjectDistanceLimit = subject.MaximumDistance,
            SubjectDistanceSource = subject.Source
        };
    }
}
