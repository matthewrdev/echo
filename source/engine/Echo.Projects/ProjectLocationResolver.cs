using Echo.Models;

namespace Echo.Projects;

public sealed class ProjectLocationResolver : IProjectLocationResolver
{
    public ProjectLocation Resolve(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var isEchoPath = full.EndsWith(".echo", StringComparison.OrdinalIgnoreCase);
        if (!Path.Exists(full) && isEchoPath)
        {
            var migrated = full[..^5];
            var migratedFile = Path.Combine(migrated, Path.GetFileName(migrated) + ".echo");
            if (File.Exists(migratedFile))
            {
                full = migratedFile;
            }
        }

        var explicitFile = isEchoPath && !Directory.Exists(full);
        var root = explicitFile ? Path.GetDirectoryName(full)! : full;
        var files = Directory.Exists(root)
            ? Directory.EnumerateFiles(root).Where(file => file.EndsWith(".echo", StringComparison.OrdinalIgnoreCase)).ToArray()
            : [];
        var differentFile = explicitFile && files.Length == 1 && files[0] != full;
        if (files.Length > 1 || differentFile)
        {
            throw new EchoException("Each project folder must contain exactly one .echo project file.", 2);
        }

        var legacy = Path.Combine(root, "project.bin");
        if (File.Exists(legacy) && files.Length > 0)
        {
            throw new EchoException("The folder contains both project.bin and an .echo project file. Resolve the duplicate before opening it.", 2);
        }

        var projectFile = explicitFile ? full : files.FirstOrDefault() ?? (File.Exists(legacy) ? legacy
            : Path.Combine(root, Path.GetFileName(root) + ".echo"));
        return new ProjectLocation(root, projectFile);
    }
}
