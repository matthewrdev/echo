using Echo.Cli;
using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class ProjectLayoutTests
{
    private readonly ICommandApplication application;
    private readonly IProjectStoreFactory stores;
    private readonly IProjectLayoutMigrator migrator;

    public ProjectLayoutTests(ICommandApplication application, IProjectStoreFactory stores, IProjectLayoutMigrator migrator)
    {
        this.application = application;
        this.stores = stores;
        this.migrator = migrator;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Named project files open by file or folder and reject duplicate manifests", VerifyProjectFiles);
        tests.Run("Legacy package migration preserves snapshot and run bytes and resolves old paths", VerifyMigration);
        tests.Run("Layout migration rejects occupied destinations and active projects without changing data", VerifyRejections);
        tests.Run("Plain legacy folders migrate in place without changing project identity", VerifyPlainFolder);
    }

    private void VerifyProjectFiles()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-project-files-");
        try
        {
            var file = Path.Combine(scratch.FullName, "Cliff", "North face.echo");
            var store = stores.Open(file);
            store.Init("North face");
            Check(File.Exists(file) && !File.Exists(store.PathFor("project.bin")), "The named file holds the snapshot");
            Check(stores.Open(store.Root).Load().Id == stores.Open(file).Load().Id, "File and folder identify one project");
            Check(stores.Open(store.Root + Path.DirectorySeparatorChar).ProjectFile == file, "Trailing directory separators are accepted");
            Check(migrator.Migrate(store) == file, "An existing named project is already migrated");
            File.Copy(file, store.PathFor("Other.echo"));
            Reject(() => stores.Open(store.Root), "Ambiguous folder is rejected");
            Reject(() => stores.Open(file), "Multiple projects cannot share storage");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private void VerifyMigration()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-layout-");
        try
        {
            var legacy = Legacy(scratch.FullName, "Cliff.echo");
            var snapshot = File.ReadAllBytes(legacy.ProjectFile);
            var run = new RunData { Id = "saved", Snapshot = legacy.Load(), Status = "completed" };
            legacy.SaveRun(run);
            var saved = File.ReadAllBytes(legacy.PathFor("runs/saved/snapshot.bin"));
            File.WriteAllText(legacy.PathFor("artifacts/retained.txt"), "mesh");
            var migrated = migrator.Migrate(legacy);
            var reopened = stores.Open(migrated);
            Check(migrated == Path.Combine(scratch.FullName, "Cliff", "Cliff.echo"), "Package becomes a normal folder");
            Check(!Directory.Exists(legacy.Root), "Old package is removed");
            Check(snapshot.SequenceEqual(File.ReadAllBytes(migrated)), "Snapshot bytes are unchanged");
            Check(saved.SequenceEqual(File.ReadAllBytes(reopened.PathFor("runs/saved/snapshot.bin"))), "Saved run is unchanged");
            Check(File.ReadAllText(reopened.PathFor("artifacts/retained.txt")) == "mesh", "Artifacts survive");
            Check(stores.Open(legacy.Root).Load().Id == reopened.Load().Id, "Old package path resolves after migration");
            Check(migrator.Migrate(reopened) == migrated, "Migration is idempotent");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private void VerifyRejections()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-layout-rejections-");
        try
        {
            var legacy = Legacy(scratch.FullName, "Cliff.echo");
            var snapshot = File.ReadAllBytes(legacy.ProjectFile);
            var occupied = Path.Combine(scratch.FullName, "Cliff");
            Directory.CreateDirectory(occupied);
            Reject(() => migrator.Migrate(legacy), "Occupied destination is rejected");
            Directory.Delete(occupied);
            foreach (var operation in new[] { "run", "import", "edit" })
            {
                using var lease = legacy.Lock(operation);
                Reject(() => migrator.Migrate(legacy), "Busy project is rejected");
            }

            Check(snapshot.SequenceEqual(File.ReadAllBytes(legacy.ProjectFile)), "Rejected migration preserves the snapshot");
            Check(!Directory.Exists(occupied), "No partial destination remains");
            Directory.CreateDirectory(occupied);
            Check(application.Run(["--project", legacy.Root, "project", "migrate-layout", "--folder-name", "Cliff project"]) == 0,
                "CLI migrates into the explicitly named folder");
            var relocated = Path.Combine(scratch.FullName, "Cliff project", "Cliff project.echo");
            Check(snapshot.SequenceEqual(File.ReadAllBytes(relocated)), "Explicit collision resolution preserves snapshot bytes");
            Check(Directory.Exists(occupied), "Unrelated destination is preserved");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private void VerifyPlainFolder()
    {
        var scratch = Directory.CreateTempSubdirectory("echo-layout-plain-");
        try
        {
            var legacy = Legacy(scratch.FullName, "Cliff");
            var id = legacy.Load().Id;
            var migrated = migrator.Migrate(legacy);
            Check(Path.GetDirectoryName(migrated) == legacy.Root, "Normal folder stays in place");
            Check(!File.Exists(legacy.ProjectFile) && stores.Open(migrated).Load().Id == id, "Identity is retained");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private IProjectStore Legacy(string parent, string name)
    {
        var staging = stores.Open(Path.Combine(parent, "staging"));
        staging.Init("Cliff");
        File.Move(staging.ProjectFile, staging.PathFor("project.bin"));
        var root = Path.Combine(parent, name);
        Directory.Move(staging.Root, root);
        return stores.Open(root);
    }

    private void Reject(Action action, string message)
    {
        try
        {
            action();
        }
        catch (EchoException)
        {
            return;
        }

        throw new InvalidOperationException(message);
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
