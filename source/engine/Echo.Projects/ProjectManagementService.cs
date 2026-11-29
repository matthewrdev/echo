using Echo.Models;

namespace Echo.Projects;

public sealed class ProjectManagementService : IProjectManagementService
{
    private readonly IProjectStoreFactory storeFactory;

    public ProjectManagementService(IProjectStoreFactory storeFactory)
    {
        this.storeFactory = storeFactory;
    }

    public ProjectData Rename(IProjectStore store, string name)
    {
        return Rename(store, name, false).Data;
    }

    public ProjectRenameResult Rename(IProjectStore store, string name, bool renameFolder)
    {
        var trimmed = name.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Any(char.IsControl))
        {
            throw new EchoException("Enter a project name without control characters.", 2);
        }

        var destination = renameFolder ? RenameDestination(store.Root, trimmed) : store.Root;
        using var run = store.Lock("run");
        using var import = store.Lock("import");
        if (destination == store.Root)
        {
            return new ProjectRenameResult(store.Root, store.Edit(project => project.Name = trimmed));
        }

        using (store.Lock("edit"))
        {
            _ = store.Load();
            Directory.Move(store.Root, destination);
        }

        try
        {
            var moved = storeFactory.Open(destination);
            return new ProjectRenameResult(destination, moved.Edit(project => project.Name = trimmed));
        }
        catch
        {
            Directory.Move(destination, store.Root);
            throw;
        }
    }

    private string RenameDestination(string root, string name)
    {
        var directory = new DirectoryInfo(root);
        if (directory.Parent == null || directory.LinkTarget != null)
        {
            throw new EchoException("Cannot rename a filesystem root or a linked project folder.", 2);
        }

        var invalidName = name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;
        if (invalidName)
        {
            throw new EchoException("Enter a folder name without slashes, colons or control characters.", 2);
        }

        var extension = directory.Extension;
        var folderName = name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name : name + extension;
        var destination = Path.Combine(directory.Parent.FullName, folderName);
        if (destination != root && Path.Exists(destination))
        {
            throw new EchoException($"A file or folder already exists at {destination}. Choose another name.", 2);
        }

        return destination;
    }

    public void Delete(IProjectStore store, string confirmation)
    {
        using var run = store.Lock("run");
        using var import = store.Lock("import");
        using var edit = store.Lock("edit");
        var project = store.Load();
        if (string.IsNullOrWhiteSpace(confirmation) || confirmation != project.Id)
        {
            throw new EchoException("Deletion requires --confirm with the current project ID.", 2);
        }

        var directory = new DirectoryInfo(store.Root);
        if (directory.Parent == null || directory.LinkTarget != null)
        {
            throw new EchoException("Cannot delete a filesystem root or a linked project folder.", 2);
        }

        Directory.Delete(store.Root, recursive: true);
    }
}
