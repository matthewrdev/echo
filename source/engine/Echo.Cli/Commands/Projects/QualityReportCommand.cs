using Echo.Pipeline.Previews;
using Echo.Telemetry;
using System.Text.Json;
using Echo.Handoff;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Projects;

namespace Echo.Cli.Commands.Projects;

public sealed class QualityReportCommand : ICliCommand
{
    private readonly IPerformanceTraceStore traces;
    private readonly IProjectStoreFactory stores;
    private readonly IStagePreviewArtifacts previews;
    private readonly IProjectInspector inspector;
    private readonly ICommandOutput output;

    public QualityReportCommand(IProjectStoreFactory stores, IProjectInspector inspector, ICommandOutput output, IStagePreviewArtifacts previews, IPerformanceTraceStore traces)
    {
        this.previews = previews;
        this.traces = traces;
        this.stores = stores;
        this.inspector = inspector;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["quality-report"];
    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("quality-report", "--project PATH quality-report [--run RUN_ID]", "Read quality statistics for one saved reconstruction.")
    ];

    public int Execute(Arguments args)
    {
        var store = stores.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        var inspection = inspector.Inspect(store, args.Get("run", "latest")!);
        var run = inspection.Run ?? throw new EchoException("Choose a saved processing run.", 2);
        var scene = inspection.Reconstruction ?? new ReconstructionScene();
        var quality = ReconstructionQualityAnalyzer.Analyze(run.Snapshot, scene);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        quality.SettingsJson = JsonSerializer.Serialize(run.Snapshot.Settings, options);
        if (run.Artifacts.TryGetValue("alignment", out var alignment))
        {
            var survey = store.PathFor(alignment + "/survey-control.json");
            if (File.Exists(survey))
            {
                quality.Survey = JsonSerializer.Deserialize<SurveyControlReport>(File.ReadAllText(survey), options);
            }
        }

        if (run.Artifacts.ContainsKey("features"))
        {
            foreach (var photo in quality.Photos)
            {
                try
                {
                    photo.DetectedFeatures = previews.Features(store, run, photo.Id).Features.Count;
                }
                catch (Exception error) when (error is IOException or EchoException)
                {
                    photo.DetectedFeatures = null;
                }
            }
        }
        var traceDirectory = store.PathFor($"runs/{run.Id}");
        var trace = traces.List(traceDirectory).FirstOrDefault();
        if (trace != null)
        {
            QualityTraceStatistics.Apply(quality, traces.Read(traceDirectory, trace.Id));
        }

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
            Warnings = [.. scene.Warnings, .. inspection.Warnings],
            Cameras = scene.Cameras.Take(2000).Select(camera => new HandoffCamera
            {
                ImageId = camera.ImageId,
                Centre = camera.Centre,
                Rotation = camera.Rotation,
                FocalPixels = double.IsFinite(camera.FocalPixels) && camera.FocalPixels > 0 ? camera.FocalPixels : null
            }).ToList(),
            Photos = run.Snapshot.Images.Where(photo => photo.Enabled && !photo.Discarded).Take(5000)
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

        if (scene.Cameras.Count > 2000)
        {
            result.Warnings.Add("Camera diagram is limited to 2,000 cameras; statistics include all cameras.");
        }

        output.Write(result);
        return 0;
    }
}
