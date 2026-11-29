using Echo.Cli;
using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class ProjectCloneTests
{
    private readonly ICommandApplication application;
    private readonly IProjectStoreFactory stores;

    public ProjectCloneTests(ICommandApplication application, IProjectStoreFactory stores)
    {
        this.application = application;
        this.stores = stores;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Project cloning copies selected results and dependencies with independent identity and files", VerifySelection);
        tests.Run("Project cloning without artifacts preserves inputs and settings without saved runs", VerifyInputsOnly);
        tests.Run("Project cloning rejects invalid destinations, missing artifacts and busy sources", VerifyRejections);
    }

    private void VerifySelection()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-clone-");
        try
        {
            var source = CreateSource(scratch.FullName);
            var before = File.ReadAllBytes(source.PathFor("project.bin"));
            Check(Clone(source, "Selected", "artifacts/mesh/mesh-a") == 0, "Clone selected mesh succeeds");
            var copy = stores.Open(Path.Combine(scratch.FullName, "Selected.echo"));
            Check(copy.Load().Id != source.Load().Id && copy.Load().Name == "Selected", "Copy has its own name and identity");
            Check(File.Exists(copy.PathFor("artifacts/mesh/mesh-a/mesh.ply")), "Selected output is copied");
            Check(File.Exists(copy.PathFor("artifacts/fusion/fusion-a/volume.bin")), "Transitive dependency is copied");
            Check(!Directory.Exists(copy.PathFor("artifacts/texture")), "Unselected output is not copied");
            Check(!Directory.Exists(copy.PathFor("work")), "Temporary work is not copied");
            var run = copy.GetRun();
            Check(run.Snapshot.Id == copy.Load().Id && run.Snapshot.Name == "Selected", "Run belongs to the copy");
            Check(run.Artifacts.Count == 2 && run.Artifacts.Values.All(path => Directory.Exists(copy.PathFor(path))),
                "Run references only retained artifacts");
            Check(run.Status == "cancelled" && run.ProcessingMetadataFile == null, "Partial run can rebuild omitted stages");
            Check(copy.Load().StageRevisions["mesh"] == "fingerprint", "Algorithm fingerprint is unchanged");
            File.WriteAllText(copy.PathFor("sources/photo.jpg"), "changed copy");
            File.WriteAllText(copy.PathFor("artifacts/mesh/mesh-a/mesh.ply"), "changed mesh");
            Check(File.ReadAllText(source.PathFor("sources/photo.jpg")) == "photo", "Source photo is independent");
            Check(File.ReadAllText(source.PathFor("artifacts/mesh/mesh-a/mesh.ply")) == "mesh", "Source artifact is independent");
            Check(before.SequenceEqual(File.ReadAllBytes(source.PathFor("project.bin"))), "Source manifest is unchanged");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private void VerifyInputsOnly()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-clone-inputs-");
        try
        {
            var source = CreateSource(scratch.FullName);
            Check(Clone(source, "Inputs") == 0, "Clone without artifacts succeeds");
            var copy = stores.Open(Path.Combine(scratch.FullName, "Inputs.echo"));
            Check(copy.Load().Images.Count == 1 && copy.Load().Settings.FaceLimit == 123456, "Photos and settings are retained");
            Check(File.ReadAllText(copy.PathFor("previews/photo.jpg")) == "preview", "Photo previews are copied");
            Check(copy.ListRuns().Count == 0 && !Directory.EnumerateFileSystemEntries(copy.PathFor("artifacts")).Any(),
                "No stale results or saved runs remain");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private void VerifyRejections()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-clone-reject-");
        try
        {
            var source = CreateSource(scratch.FullName);
            foreach (var name in new[] { "", "Original", "original.echo", "../escape", "Bad:name", "Bad\nname" })
            {
                Check(Clone(source, name) == 2, "Reject invalid or existing name");
            }

            Check(Clone(source, "Missing", "artifacts/mesh/missing") == 2, "Reject missing selected artifact");
            Check(Clone(source, "Escape", "artifacts/../sources") == 2, "Reject path traversal");
            foreach (var operation in new[] { "run", "import", "edit" })
            {
                using var lease = source.Lock(operation);
                Check(Clone(source, "Busy") == 6, "Reject copying during source mutation");
            }

            File.CreateSymbolicLink(source.PathFor("sources/link.jpg"), source.PathFor("sources/photo.jpg"));
            Check(Clone(source, "Linked") == 2, "Reject links without leaving a partial destination");
            Check(Directory.GetDirectories(scratch.FullName).Length == 1, "Failed copies clean up staging folders");
            Check(source.Load().Name == "Original", "Source is unchanged after failures");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private IProjectStore CreateSource(string parent)
    {
        var source = stores.Open(Path.Combine(parent, "original.echo"));
        source.Init("Original");
        File.WriteAllText(source.PathFor("sources/photo.jpg"), "photo");
        File.WriteAllText(source.PathFor("previews/photo.jpg"), "preview");
        source.Edit(project =>
        {
            project.Images.Add(new Photo { Id = "photo", Source = "sources/photo.jpg", Preview = "previews/photo.jpg" });
            project.Settings.FaceLimit = 123456;
            project.StageRevisions["mesh"] = "fingerprint";
        });
        Directory.CreateDirectory(source.PathFor("artifacts/mesh/mesh-a"));
        Directory.CreateDirectory(source.PathFor("artifacts/fusion/fusion-a"));
        Directory.CreateDirectory(source.PathFor("artifacts/texture/texture-a"));
        Directory.CreateDirectory(source.PathFor("work"));
        File.WriteAllText(source.PathFor("artifacts/mesh/mesh-a/mesh.ply"), "mesh");
        File.WriteAllText(source.PathFor("artifacts/mesh/mesh-a/processing.json"), "{\"input\":\"artifacts/fusion/fusion-a\"}");
        File.WriteAllText(source.PathFor("artifacts/fusion/fusion-a/volume.bin"), "fusion");
        File.WriteAllText(source.PathFor("artifacts/fusion/fusion-a/units.json"), "[\"artifacts/mesh/mesh-a\"]");
        File.WriteAllText(source.PathFor("artifacts/texture/texture-a/atlas.jpg"), "texture");
        source.SaveRun(new RunData
        {
            Id = Guid.NewGuid().ToString("N"),
            Snapshot = source.Load(),
            Status = "completed",
            Target = "texture",
            Artifacts = new Dictionary<string, string>
            {
                ["fusion"] = "artifacts/fusion/fusion-a",
                ["mesh"] = "artifacts/mesh/mesh-a",
                ["texture"] = "artifacts/texture/texture-a"
            }
        });
        return source;
    }

    private int Clone(IProjectStore source, string name, string? artifacts = null)
    {
        var arguments = new List<string> { "--project", source.Root, "project", "clone", "--name", name };
        if (artifacts != null)
        {
            arguments.AddRange(["--artifacts", artifacts]);
        }

        return application.Run(arguments.ToArray());
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
