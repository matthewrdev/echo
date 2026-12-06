using Echo.Depth;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.DepthEstimation;
using Echo.Projects;

namespace Echo.Tests;

public sealed class DepthRangePreviewTests
{
    private readonly IDepthRangePreviewService previews;
    private readonly IProjectStoreFactory stores;
    private readonly IFileOperations files;
    private readonly IJsonCodec json;

    public DepthRangePreviewTests(IDepthRangePreviewService previews, IProjectStoreFactory stores, IFileOperations files, IJsonCodec json)
    {
        this.previews = previews;
        this.stores = stores;
        this.files = files;
        this.json = json;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Depth range preview uses the processing estimator and preserves saved inputs", Preview);
    }

    private void Preview()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-range-preview-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(directory);
        store.Init("Depth preview");
        try
        {
            Check(previews.Estimate(store, "latest", null, default).UnavailableReason != null, "Missing alignment has an explicit empty state");
            var project = store.Load();
            project.Images = [new Photo { Id = "a", Width = 800, Height = 600, FocalPixels = 600 },
                new Photo { Id = "b", Width = 800, Height = 600, FocalPixels = 600 }];
            var scene = new ReconstructionScene
            {
                Origin = new GeoPosition(),
                Cameras = [new CameraPose { ImageId = "a" }, new CameraPose { ImageId = "b", Centre = [5, 0, 0] }]
            };
            for (var index = 0; index < 100; index++)
            {
                scene.Points.Add(new CloudPoint { ImageA = "a", ImageB = "b", Position = [(index % 10 - 5) * .5, 0, 40 + index % 7], Error = .1 });
            }

            var run = new RunData { Id = Guid.NewGuid().ToString("N"), Snapshot = project, Status = "completed", Target = "alignment" };
            run.Artifacts["alignment"] = "artifacts/alignment/preview-test";
            files.AtomicData(store.PathFor(run.Artifacts["alignment"] + "/scene.json"), scene, default);
            store.SaveRun(run);
            var beforeProject = files.HashFile(store.ProjectFile);
            var beforeRun = files.HashFile(store.PathFor($"runs/{run.Id}/snapshot.bin"));
            foreach (var mode in new[] { SubjectDistanceMode.Auto, SubjectDistanceMode.Manual, SubjectDistanceMode.Off })
            {
                var settings = new Settings { SubjectDistanceMode = mode, SubjectDistanceLimit = 30 };
                var result = previews.Estimate(store, run.Id, settings, default);
                var input = json.Clone(project);
                input.Settings = settings;
                var subject = SubjectDistancePlanner.Estimate(input, scene, default);
                var expected = scene.Cameras.Select(camera => SubjectDistanceFilter.Limit(
                    DepthRangeEstimator.Estimate(input, scene, input.Images.Single(photo => photo.Id == camera.ImageId), camera, default, subject.MaximumDistance), subject)).ToArray();
                Check(result.ImageCount == 2 && result.IsMetric, "The preview includes both georeferenced cameras");
                Check(result.NearMinimum == expected.Min(range => range.Near) && result.FarMaximum == expected.Max(range => range.Far),
                    "Displayed limits match the depth estimator, including subject limiting");
            }

            var manual = previews.Estimate(store, run.Id,
                new Settings { DepthRangeAutomatic = false, DepthNear = 4, DepthFar = 20, SubjectDistanceMode = SubjectDistanceMode.Off }, default);
            Check(manual.NearMinimum == 4 && manual.FarMaximum == 20, "Manual settings remain explicit");
            Check(files.HashFile(store.ProjectFile) == beforeProject && files.HashFile(store.PathFor($"runs/{run.Id}/snapshot.bin")) == beforeRun,
                "Preview must not change project or frozen run settings");
            try
            {
                previews.Estimate(store, run.Id, null, new CancellationToken(true));
                throw new InvalidOperationException("Cancelled preview unexpectedly completed");
            }
            catch (OperationCanceledException)
            {
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
