using Echo.Cli;
using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class ImageSetTests
{
    private readonly ICommandApplication application;
    private readonly IProjectStoreFactory stores;

    public ImageSetTests(ICommandApplication application, IProjectStoreFactory stores)
    {
        this.application = application;
        this.stores = stores;
    }

    internal void Run(TestSuite tests)
    {
        var root = Path.Combine(Path.GetTempPath(), "echo-image-sets-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(root);
        store.Init("Image sets");
        try
        {
            store.Edit(project =>
            {
                project.Images =
                [
                    new Photo { Id = "a", Name = "a.jpg", Sets = ["photos", "shared"] },
                    new Photo { Id = "b", Name = "b.jpg", Enabled = false, Sets = ["photos"] },
                    new Photo { Id = "c", Name = "c.jpg", Sets = ["other"] }
                ];
                project.Catalog.Artifacts[0].Filters = [new ProjectArtifactFilter { Kind = "imageSet", ImageSets = ["photos", "other"] }];
            });
            var run = new RunData { Id = Guid.NewGuid().ToString("N"), Snapshot = store.Load(), Status = "completed", Target = "features" };
            store.SaveRun(run);
            var frozen = File.ReadAllBytes(store.PathFor($"runs/{run.Id}/snapshot.bin"));

            tests.Run("Renaming image sets preserves membership, filters, photo data and saved runs", () =>
            {
                Check(application.Run(["--project", root, "sets", "rename", "photos", "--name", "  Eagle Rock flight 1  "]) == 0,
                    "The desktop rename command accepts names containing spaces");
                var project = store.Load();
                Check(project.Images[0].Sets.SequenceEqual(["Eagle Rock flight 1", "shared"]), "Other memberships stay attached");
                Check(project.Images[1].Sets.SequenceEqual(["Eagle Rock flight 1"]) && !project.Images[1].Enabled,
                    "Hidden and disabled photos are renamed without changing their processing selection");
                Check(project.Images[2].Sets.SequenceEqual(["other"]) && project.Images[0].Name == "a.jpg", "Other sets and filenames are unchanged");
                Check(project.Catalog.Artifacts[0].Filters[0].ImageSets.SequenceEqual(["Eagle Rock flight 1", "other"]),
                    "Artefact filters continue selecting the same photos");
                Check(frozen.SequenceEqual(File.ReadAllBytes(store.PathFor($"runs/{run.Id}/snapshot.bin"))), "Saved runs remain immutable");
            });
            tests.Run("Invalid image set renames cannot merge sets or partially edit a project", () =>
            {
                var before = File.ReadAllBytes(store.ProjectFile);
                foreach (var name in new[] { "other", " ", "All sets", "Ungrouped", "bad\nname" })
                {
                    Check(application.Run(["--project", root, "sets", "rename", "Eagle Rock flight 1", "--name", name]) == 2,
                        "Invalid or duplicate names are rejected");
                }

                Check(application.Run(["--project", root, "sets", "rename", "missing", "--name", "new"]) == 2, "Missing sets are rejected");
                Check(before.SequenceEqual(File.ReadAllBytes(store.ProjectFile)), "Rejected renames leave all project data unchanged");
            });
            tests.Run("Image set renaming respects the processing lock", () =>
            {
                var before = File.ReadAllBytes(store.ProjectFile);
                using var lease = store.Lock("run");
                Check(application.Run(["--project", root, "sets", "rename", "Eagle Rock flight 1", "--name", "new"]) == 6,
                    "Active processing prevents renaming");
                Check(before.SequenceEqual(File.ReadAllBytes(store.ProjectFile)), "Locked project stays unchanged");
            });
            tests.Run("Image set removal respects the processing lock and rejects missing sets", () =>
            {
                var before = File.ReadAllBytes(store.ProjectFile);
                Check(application.Run(["--project", root, "sets", "remove", "missing"]) == 2, "Missing sets are rejected");
                using var lease = store.Lock("run");
                Check(application.Run(["--project", root, "sets", "remove", "Eagle Rock flight 1"]) == 6,
                    "Active processing prevents removal");
                Check(before.SequenceEqual(File.ReadAllBytes(store.ProjectFile)), "Rejected removals leave project data unchanged");
            });
            tests.Run("Removing an image set keeps photos, other memberships, filter constraints and saved runs", () =>
            {
                Check(application.Run(["--project", root, "sets", "remove", "Eagle Rock flight 1"]) == 0, "Set removal succeeds");
                var project = store.Load();
                Check(project.Images.Count == 3 && project.Images[0].Name == "a.jpg", "Photos are retained");
                Check(project.Images[0].Sets.SequenceEqual(["shared"]), "Other memberships are retained");
                Check(project.Images[1].Sets.Count == 0 && !project.Images[1].Enabled, "Disabled photos become ungrouped without being enabled");
                Check(project.Images[2].Sets.SequenceEqual(["other"]), "Unrelated sets are unchanged");
                Check(project.Catalog.Artifacts[0].Filters[0].ImageSets.SequenceEqual(["Eagle Rock flight 1", "other"]),
                    "Filter constraints remain so removal cannot broaden selection");
                Check(frozen.SequenceEqual(File.ReadAllBytes(store.PathFor($"runs/{run.Id}/snapshot.bin"))), "Saved runs remain immutable");
            });
        }
        finally
        {
            Directory.Delete(root, true);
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
