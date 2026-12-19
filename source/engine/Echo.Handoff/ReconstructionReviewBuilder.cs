using System.Text.Json;
using Echo.Models;
using Echo.Pipeline.Previews;
using Echo.Projects;
using Echo.Telemetry;

namespace Echo.Handoff;

public sealed class ReconstructionReviewBuilder : IReconstructionReviewBuilder
{
    public const int MaximumCameras = 2000;
    public const int MaximumPhotos = 5000;
    private readonly IStagePreviewArtifacts previews;
    private readonly IPerformanceTraceStore traces;

    public ReconstructionReviewBuilder(IStagePreviewArtifacts previews, IPerformanceTraceStore traces)
    {
        this.previews = previews;
        this.traces = traces;
    }

    public HandoffReview Build(IProjectStore store, RunData run, Func<string, string> validatePath, bool mobile)
    {
        var completed = run.Artifacts.TryGetValue("alignment", out var folder);
        if (!completed && !run.Artifacts.TryGetValue("alignmentPreview", out folder))
        {
            return BuildScene(new ReconstructionScene());
        }

        validatePath(store.PathFor(folder + (completed ? "/scene.json" : "/preview.bin")));
        return previews.ReadAlignment(store, run, BuildScene);

        HandoffReview BuildScene(ReconstructionScene scene)
        {
            var tooLarge = scene.Cameras.Count > MaximumCameras || run.Snapshot.Images.Count > MaximumPhotos;
            if (mobile && tooLarge)
            {
                throw new EchoException("This run is too large for mobile review. Use a smaller capture set.", 2);
            }

            var result = CreateReview(store, run, scene, validatePath);
            if (completed)
            {
                ReconstructionQualityAnalyzer.AddAlignmentWarning(run.Snapshot, scene, result.Warnings);
            }

            if (scene.Cameras.Count > MaximumCameras)
            {
                result.Warnings.Add("Camera diagram is limited to 2,000 cameras; statistics include all cameras.");
            }

            return result;
        }
    }

    private HandoffReview CreateReview(IProjectStore store, RunData run, ReconstructionScene scene, Func<string, string> validatePath)
    {
        var quality = ReadQuality(store, run, scene, validatePath);
        var placed = scene.Cameras.Select(camera => camera.ImageId).ToHashSet();
        var result = new HandoffReview
        {
            ProjectId = run.Snapshot.Id,
            ProjectName = run.Snapshot.Name,
            RunId = run.Id,
            CreatedUtc = run.Created.ToString("O"),
            Status = run.Status,
            CompletedStages = run.Artifacts.Keys.ToList(),
            Frame = scene.Frame,
            Origin = scene.Origin,
            Georeferenced = scene.Origin != null,
            Quality = quality,
            Warnings = [.. scene.Warnings],
            Cameras = scene.Cameras.Take(MaximumCameras).Select(camera => new HandoffCamera
            {
                ImageId = camera.ImageId,
                Centre = camera.Centre,
                Rotation = camera.Rotation,
                FocalPixels = double.IsFinite(camera.FocalPixels) && camera.FocalPixels > 0 ? camera.FocalPixels : null
            }).ToList(),
            Photos = run.Snapshot.Images.Where(photo => photo.Enabled && !photo.Discarded).Take(MaximumPhotos)
                .Select(photo => new HandoffPhoto { Id = photo.Id, Name = photo.Name, Hash = photo.Hash, Placed = placed.Contains(photo.Id) }).ToList()
        };
        result.PointPhotos = [];
        var retainedCameraIds = result.Cameras.Select(camera => camera.ImageId).ToHashSet();
        var count = Math.Min(20000, scene.Points.Count);
        for (var index = 0; index < count; index++)
        {
            var point = scene.Points[(int)((long)index * scene.Points.Count / count)];
            result.Points.Add(point.Position);
            result.PointPhotos.Add(new[] { point.ImageA, point.ImageB }.Where(retainedCameraIds.Contains).Distinct().ToArray());
        }

        return result;
    }

    private QualityStatistics ReadQuality(IProjectStore store, RunData run, ReconstructionScene scene, Func<string, string> validatePath)
    {
        var quality = ReconstructionQualityAnalyzer.Analyze(run.Snapshot, scene);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        quality.SettingsJson = JsonSerializer.Serialize(run.Snapshot.Settings, options);
        if (run.Artifacts.TryGetValue("alignment", out var alignment))
        {
            var survey = store.PathFor(alignment + "/survey-control.json");
            if (File.Exists(survey))
            {
                quality.Survey = JsonSerializer.Deserialize<SurveyControlReport>(File.ReadAllText(validatePath(survey)), options);
            }
        }

        previews.ReadFeatureCounts(store, run, quality.Photos, validatePath);
        var traceDirectory = store.PathFor($"runs/{run.Id}");
        var trace = traces.List(traceDirectory).FirstOrDefault();
        if (trace != null)
        {
            QualityTraceStatistics.Apply(quality, traces.Read(traceDirectory, trace.Id));
        }

        return quality;
    }
}
