using Echo.Models;

namespace Echo.Projects;

public sealed class ProjectLocationResolver : IProjectLocationResolver
{
    public ProjectLocation Resolve(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var isEchoPath = full.EndsWith(".echo", StringComparison.OrdinalIgnoreCase);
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

        var projectFile = explicitFile ? full : files.FirstOrDefault() ?? Path.Combine(root, Path.GetFileName(root) + ".echo");
        return new ProjectLocation(root, projectFile);
    }
}
