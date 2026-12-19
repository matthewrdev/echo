using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class ProjectLayoutTests
{
    private readonly IProjectStoreFactory stores;

    public ProjectLayoutTests(IProjectStoreFactory stores)
    {
        this.stores = stores;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Named project files open by file or folder and reject duplicate manifests", VerifyProjectFiles);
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
            File.Copy(file, store.PathFor("Other.echo"));
            Reject(() => stores.Open(store.Root), "Ambiguous folder is rejected");
            Reject(() => stores.Open(file), "Multiple projects cannot share storage");
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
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
}
