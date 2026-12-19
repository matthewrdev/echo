using Echo.Cli;
using Echo.Imaging;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Tests;

public sealed class RunOptionsFixture
{
    private readonly ICommandApplication application;
    private readonly IProjectStoreFactory stores;
    private readonly IRasterImageService images;
    private readonly IFileOperations files;

    public RunOptionsFixture(ICommandApplication application, IProjectStoreFactory stores, IRasterImageService images, IFileOperations files)
    {
        this.application = application;
        this.stores = stores;
        this.images = images;
        this.files = files;
    }

    public void Verify(string[] overrides, string[] resumeOverrides, Action<Settings, Settings> verify, Action<Settings>? configure = null)
    {
        var directory = Directory.CreateTempSubdirectory("echo-run-options-");
        try
        {
            var store = stores.Open(directory.FullName);
            store.Init("Run options");
            var photos = new List<Photo>();
            for (var index = 0; index < 2; index++)
            {
                using var bitmap = new SKBitmap(64, 64);
                bitmap.Erase(new SKColor((byte)(60 + index * 20), 100, 120));
                var path = $"source-{index}.png";
                images.Save(bitmap, store.PathFor(path), SKEncodedImageFormat.Png);
                photos.Add(new Photo
                {
                    Id = index.ToString(),
                    Name = path,
                    Source = path,
                    SourceHash = files.HashFile(store.PathFor(path)),
                    Width = 64,
                    Height = 64,
                    FocalPixels = 64
                });
            }

            store.Edit(project =>
            {
                project.Images = photos;
                project.Settings.FeatureWidth = 64;
                project.Settings.FeatureLimit = 32;
                project.Settings.DetectLines = false;
                project.Settings.ComputeBackend = ComputeBackend.Cpu;
                configure?.Invoke(project.Settings);
            });
            var before = File.ReadAllBytes(store.ProjectFile);
            Check(application.Run(["--project", directory.FullName, "run", "start", "--target", "features", .. overrides]) == 0,
                "The CLI accepts run overrides");
            var first = store.GetRun();
            Check(before.SequenceEqual(File.ReadAllBytes(store.ProjectFile)), "Run overrides leave the project unchanged");

            var manifest = store.PathFor($"runs/{first.Id}/run.json");
            var saved = File.ReadAllBytes(manifest);
            Check(application.Run(["--project", directory.FullName, "run", "resume", first.Id, .. resumeOverrides]) == 2,
                "Resume refuses to change frozen inputs");
            Check(saved.SequenceEqual(File.ReadAllBytes(manifest)), "Rejected resume leaves its snapshot unchanged");

            Check(application.Run(["--project", directory.FullName, "run", "start", "--target", "features"]) == 0,
                "A subsequent run uses the project defaults");
            var second = store.GetRun();
            verify(first.Snapshot.Settings, second.Snapshot.Settings);
            Check(second.Artifacts["features"] == first.Artifacts["features"], "Overrides preserve upstream feature checkpoints");
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
