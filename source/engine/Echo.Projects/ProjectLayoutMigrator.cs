using Echo.Models;

namespace Echo.Projects;

public sealed class ProjectLayoutMigrator : IProjectLayoutMigrator
{
    public string Migrate(IProjectStore store, string? folderName = null)
    {
        var directory = new DirectoryInfo(store.Root);
        var linked = directory.LinkTarget != null || new FileInfo(store.ProjectFile).LinkTarget != null;
        if (directory.Parent == null || linked)
        {
            throw new EchoException("Cannot migrate a filesystem root or a linked project.", 2);
        }

        var package = directory.Name.EndsWith(".echo", StringComparison.OrdinalIgnoreCase);
        var alreadyMigrated = !package && store.ProjectFile.EndsWith(".echo", StringComparison.OrdinalIgnoreCase);
        if (alreadyMigrated && folderName == null)
        {
            _ = store.Load();
            return store.ProjectFile;
        }

        if (folderName != null)
        {
            var invalidName = string.IsNullOrWhiteSpace(folderName) || folderName is "." or "..";
            var invalidCharacters = folderName.Any(char.IsControl) || folderName.IndexOfAny(['/', '\\', ':']) >= 0;
            var invalidFolder = invalidName || invalidCharacters || folderName.EndsWith(".echo", StringComparison.OrdinalIgnoreCase);
            if (invalidFolder)
            {
                throw new EchoException("Choose a plain folder name without slashes, colons or control characters.", 2);
            }
        }

        var destination = folderName != null ? Path.Combine(directory.Parent.FullName, folderName)
            : package ? store.Root[..^5] : store.Root;
        var moving = destination != store.Root;
        if (moving && Path.Exists(destination))
        {
            throw new EchoException($"A file or folder already exists at {destination}. Choose another --folder-name before migrating this project.", 2);
        }

        var filename = Path.GetFileName(destination) + ".echo";
        var original = store.ProjectFile;
        var renamed = Path.Combine(store.Root, filename);
        if (original != renamed && Path.Exists(renamed))
        {
            throw new EchoException($"A file already exists at {renamed}.", 2);
        }

        using var run = store.Lock("run");
        using var import = store.Lock("import");
        using var edit = store.Lock("edit");
        _ = store.Load();
        if (original != renamed)
        {
            File.Move(original, renamed);
        }

        try
        {
            if (moving)
            {
                Directory.Move(store.Root, destination);
            }
        }
        catch
        {
            if (original != renamed)
            {
                File.Move(renamed, original);
            }

            throw;
        }

        return Path.Combine(destination, filename);
    }
}
