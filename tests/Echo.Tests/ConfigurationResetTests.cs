using Echo.Cli;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class ConfigurationResetTests
{
    private readonly ICommandApplication application;
    private readonly IProjectStoreFactory stores;
    private readonly IJsonCodec json;

    public ConfigurationResetTests(ICommandApplication application, IProjectStoreFactory stores, IJsonCodec json)
    {
        this.application = application;
        this.stores = stores;
        this.json = json;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Project defaults reset every stage and artefact override while preserving inputs and saved runs", VerifyReset);
        tests.Run("Project defaults reset rejects active work and invalid arguments without changing the project", VerifyRejections);
    }

    private void VerifyReset()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-config-reset-");
        try
        {
            var store = stores.Open(Path.Combine(scratch.FullName, "custom"));
            var baseline = stores.Open(Path.Combine(scratch.FullName, "baseline"));
            store.Init("Custom");
            baseline.Init("Other project");
            var otherBytes = File.ReadAllBytes(baseline.ProjectFile);
            var original = store.Edit(project =>
            {
                project.Settings.ProcessingKind = ProcessingKind.Lod;
                project.Settings.LodDepth = 3;
                project.Settings.FeatureWidth = 1000;
                project.Settings.ProcessingMemoryBudgetMb = 1024;
                project.Settings.TextureSize = 1024;
                project.Images.Add(new Photo { Id = "photo", Name = "photo.jpg", Source = "sources/photo.jpg", Enabled = false });
                project.Catalog.Artifacts[0].Settings = new Settings { DepthWidth = 512 };
                project.Catalog.Artifacts.Add(new ProjectArtifact
                {
                    Id = "detail",
                    Name = "Detail",
                    ImageIds = ["photo"],
                    Settings = new Settings { TextureSize = 2048 }
                });
            });
            File.WriteAllText(store.PathFor("sources/photo.jpg"), "original photo");
            File.WriteAllText(store.PathFor("artifacts/retained.txt"), "saved mesh");
            store.SaveRun(new RunData { Id = "saved", Snapshot = original, Status = "completed" });
            var runSnapshot = File.ReadAllBytes(store.PathFor("runs/saved/snapshot.bin"));

            Check(application.Run(["--project", store.ProjectFile, "config", "reset"]) == 0, "Reset succeeds through the CLI");
            var reset = store.Load();
            Check(json.Encode(reset.Settings) == json.Encode(baseline.Load().Settings), "Every setting matches a new project");
            Check(reset.Catalog.Artifacts.All(artifact => artifact.Settings == null), "All artefacts inherit baseline settings");
            Check(reset.Catalog.Artifacts.Single(artifact => artifact.Id == "detail").ImageIds!.SequenceEqual(["photo"]),
                "Artefact input selections remain intact");
            Check(reset.Id == original.Id && reset.Name == original.Name && reset.Revision == original.Revision + 1,
                "Reset saves once and preserves project identity");
            Check(reset.Images.Count == 1 && !reset.Images[0].Enabled, "Photo membership and discard state are preserved");
            Check(File.ReadAllText(store.PathFor("sources/photo.jpg")) == "original photo", "Imported photo is preserved");
            Check(File.ReadAllText(store.PathFor("artifacts/retained.txt")) == "saved mesh", "Saved results remain intact");
            Check(runSnapshot.SequenceEqual(File.ReadAllBytes(store.PathFor("runs/saved/snapshot.bin"))), "Resume retains saved settings");
            Check(otherBytes.SequenceEqual(File.ReadAllBytes(baseline.ProjectFile)), "Other projects remain unchanged");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private void VerifyRejections()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-config-reset-rejections-");
        try
        {
            var store = stores.Open(scratch.FullName);
            store.Init();
            var before = File.ReadAllBytes(store.ProjectFile);
            foreach (var operation in new[] { "run", "import", "edit" })
            {
                using var lease = store.Lock(operation);
                Check(application.Run(["--project", store.Root, "config", "reset"]) == 6, "Active work rejects reset");
            }

            Check(application.Run(["--project", store.Root, "config", "reset", "unexpected"]) == 2, "Invalid arguments are rejected");
            Check(before.SequenceEqual(File.ReadAllBytes(store.ProjectFile)), "Rejected resets leave settings unchanged");
        }
        finally
        {
            scratch.Delete(recursive: true);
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
