using System.Text.Json;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Alignment;
using Echo.Pipeline.Runs;
using Echo.Pipeline;
using Echo.Projects;
using Echo.Storage.Artifacts;
using Echo.Storage;

namespace Echo.Tests;

public sealed class ProjectInspectionTests
{
    private readonly IProjectStoreFactory stores;
    private readonly IProjectInspector inspector;
    private readonly IJsonCodec json;
    private readonly IBulkArtifactStore bulk;
    private readonly IAlignmentPreviewWriter previews;

    public ProjectInspectionTests(IProjectStoreFactory stores, IProjectInspector inspector, IJsonCodec json, IBulkArtifactStore bulk,
        IAlignmentPreviewWriter previews)
    {
        this.stores = stores;
        this.inspector = inspector;
        this.json = json;
        this.bulk = bulk;
        this.previews = previews;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Live alignment inspection skips packed points in summaries", () => InProject(store =>
        {
            var run = store.GetRun();
            var path = run.Artifacts["alignment"];
            run.Artifacts.Remove("alignment");
            run.Artifacts["alignmentPreview"] = path;
            store.SaveRun(run);
            var preview = new AlignmentPreview
            {
                TotalPoints = 1,
                Scene = new ReconstructionScene
                {
                    Cameras = [new CameraPose { ImageId = "live-camera" }],
                    Points = [new CloudPoint { Position = [1, 2, 3] }]
                }
            };
            var binary = store.PathFor(path + "/preview.bin");
            previews.Write(binary, preview, default);
            var result = inspector.Inspect(store, summary: true);
            Check(result.Warnings.Count == 0 && result.Reconstruction?.Cameras.Single().ImageId == "live-camera"
                && result.Reconstruction.Points.Count == 0, "Live summary lost cameras or loaded point records");
            Check(inspector.Inspect(store).Reconstruction!.Points[0].Position.SequenceEqual(new double[] { 1, 2, 3 }),
                "Full inspection lost live points");
            using (var file = File.OpenWrite(binary))
            {
                file.Position = file.Length - 4;
                file.WriteByte(255);
            }

            Check(inspector.Inspect(store, summary: true).Warnings.Count == 0, "Summary read point records unnecessarily");
            Reject(() => inspector.Inspect(store));
        }));
        tests.Run("Project summaries retain project and run data when saved alignment cannot be read", () => InProject(store =>
        {
            var scene = store.PathFor("artifacts/alignment/saved/scene.json");
            foreach (var contents in new string?[] { "{\"cameras\":[],\"points\":[]}", "{\"storage\":\"future-version\"}", "{", null })
            {
                File.Delete(scene);
                if (contents != null)
                {
                    File.WriteAllText(scene, contents);
                }

                var projectBefore = File.ReadAllBytes(store.ProjectFile);
                var runBefore = File.ReadAllBytes(store.PathFor($"runs/{store.GetRun().Id}/run.json"));
                var result = inspector.Inspect(store, summary: true);
                Check(result.Project.Id == store.Load().Id && result.Run?.Id == store.GetRun().Id, "Project and run remain available");
                Check(result.Reconstruction == null && result.Cloud?.RetainedSamples == 17, "Only the unreadable artifact is omitted");
                Check(result.Warnings.Count == 1 && result.Warnings[0].Contains("alignment", StringComparison.Ordinal), "Artifact failure is visible");
                Check(projectBefore.SequenceEqual(File.ReadAllBytes(store.ProjectFile)), "Project is not rewritten");
                Check(runBefore.SequenceEqual(File.ReadAllBytes(store.PathFor($"runs/{store.GetRun().Id}/run.json"))), "Saved run is not rewritten");
                Reject(() => inspector.Inspect(store));
            }
        }));
        tests.Run("Project summaries isolate cloud failures and preserve supported alignment", () => InProject(store =>
        {
            bulk.Write(store.PathFor("artifacts/alignment/saved/scene.json"), new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = "saved-photo" }]
            });
            var healthy = inspector.Inspect(store, summary: true);
            Check(healthy.Warnings.Count == 0 && healthy.Reconstruction?.Cameras.Count == 1, "Supported artifacts remain readable");
            Check(healthy.Cloud is { Preview.Count: 0, RetainedSamples: 17, InputSamples: 100, ImageIds: ["p"] }, "Summary retains binary metadata only");
            var full = inspector.Inspect(store);
            Check(full.Cloud?.Preview.Single().Position[2] == 3, "Full inspection reads the binary preview");
            File.WriteAllText(store.PathFor("artifacts/cloud/saved/cloud.bin"), "{");
            var result = inspector.Inspect(store, summary: true);
            Check(result.Reconstruction?.Cameras.Single().ImageId == "saved-photo" && result.Cloud == null, "Independent artifacts are preserved");
            Check(result.Warnings.Count == 1 && result.Warnings[0].Contains("cloud", StringComparison.Ordinal), "Cloud failure is visible");
            Reject(() => inspector.Inspect(store));
        }));
    }

    private void InProject(Action<IProjectStore> action)
    {
        var root = Path.Combine(Path.GetTempPath(), "echo-project-inspection-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(root);
        store.Init("Saved project");
        try
        {
            var run = new RunData
            {
                Id = Guid.NewGuid().ToString("N"),
                Status = "completed",
                Snapshot = store.Load(),
                Artifacts = new Dictionary<string, string>
                {
                    ["alignment"] = "artifacts/alignment/saved",
                    ["cloud"] = "artifacts/cloud/saved"
                }
            };
            Directory.CreateDirectory(store.PathFor($"runs/{run.Id}"));
            Directory.CreateDirectory(store.PathFor(run.Artifacts["alignment"]));
            Directory.CreateDirectory(store.PathFor(run.Artifacts["cloud"]));
            store.SaveRun(run);
            PackedTestFiles.WriteCloud(store.PathFor("artifacts/cloud/saved/cloud.bin"), new DenseCloudReport { InputSamples = 100, RetainedSamples = 17, Preview = [new CloudPoint { Position = [1, 2, 3] }], ImageIds = ["p"] });
            action(store);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private void Reject(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
        {
            return;
        }

        throw new InvalidOperationException("Full artifact inspection must retain its validation errors.");
    }
}
