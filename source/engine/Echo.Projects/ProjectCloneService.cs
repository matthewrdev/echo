using System.Text.Json;
using Echo.Models;

namespace Echo.Projects;

public sealed class ProjectCloneService : IProjectCloneService
{
    private readonly IProjectStoreFactory storeFactory;

    public ProjectCloneService(IProjectStoreFactory storeFactory)
    {
        this.storeFactory = storeFactory;
    }

    public ProjectCloneResult Clone(IProjectStore source, string name, IReadOnlyCollection<string> artifacts)
    {
        var trimmed = name.Trim();
        var destination = Destination(source.Root, trimmed);
        using var run = source.Lock("run");
        using var import = source.Lock("import");
        using var edit = source.Lock("edit");
        var original = source.Load();
        if (string.Equals(original.Name, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            throw new EchoException("Enter a different name for the copied project.", 2);
        }

        var selected = ResolveArtifacts(source, artifacts);
        var staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            var copy = storeFactory.Open(Path.Combine(staging, Path.GetFileName(destination) + ".echo"));
            CopyInputs(source, copy);
            var data = copy.Edit(project =>
            {
                project.Id = Guid.NewGuid().ToString("N");
                project.Name = trimmed;
            });
            foreach (var artifact in selected)
            {
                CopyDirectory(source.PathFor(artifact), copy.PathFor(artifact));
            }

            CopyRuns(source, copy, selected, data);
            Directory.Move(staging, destination);
            return new ProjectCloneResult(destination, data);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    private string Destination(string root, string name)
    {
        var invalidName = string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) || name is "." or "..";
        var invalidCharacters = name.IndexOfAny(['/', '\\', ':']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;
        if (invalidName || invalidCharacters)
        {
            throw new EchoException("Enter a new project name without slashes, colons or control characters.", 2);
        }

        var directory = new DirectoryInfo(root);
        RejectLink(directory);
        if (directory.Parent == null)
        {
            throw new EchoException("Cannot copy a filesystem root as a project.", 2);
        }

        var folder = name.EndsWith(".echo", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;
        if (string.IsNullOrWhiteSpace(folder) || folder is "." or "..")
        {
            throw new EchoException("Enter a project folder name.", 2);
        }

        var destination = Path.Combine(directory.Parent.FullName, folder);
        if (Path.Exists(destination))
        {
            throw new EchoException($"A file or folder already exists at {destination}. Choose another name.", 2);
        }

        return destination;
    }

    private HashSet<string> ResolveArtifacts(IProjectStore source, IReadOnlyCollection<string> requested)
    {
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>(requested);
        while (pending.TryDequeue(out var path))
        {
            if (!selected.Add(path))
            {
                continue;
            }

            var parts = path.Split('/');
            var validShape = parts.Length == 3 && parts[0] == "artifacts";
            var validParts = parts.All(part =>
            {
                var validName = part.Length > 0 && part is not "." and not "..";
                return validName && !part.Contains('\\');
            });
            if (!validShape || !validParts || !Directory.Exists(source.PathFor(path)))
            {
                throw new EchoException("Select existing artifacts from this project's storage list: " + path, 2);
            }

            RejectLink(new DirectoryInfo(source.PathFor("artifacts")));
            RejectLink(new DirectoryInfo(source.PathFor("artifacts/" + parts[1])));
            RejectLink(new DirectoryInfo(source.PathFor(path)));
            foreach (var name in new[] { "units.json", "feature-units.json", "original-units.json", "recovery.json", "processing.json" })
            {
                var file = source.PathFor(path + "/" + name);
                if (File.Exists(file))
                {
                    RejectLink(new FileInfo(file));
                    using var stream = File.OpenRead(file);
                    using var document = JsonDocument.Parse(stream);
                    QueueDependencies(document.RootElement, pending);
                }
            }
        }

        return selected;
    }

    private void QueueDependencies(JsonElement value, Queue<string> pending)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            var path = value.GetString()!;
            if (path.StartsWith("artifacts/", StringComparison.Ordinal))
            {
                pending.Enqueue(path);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in value.EnumerateArray())
            {
                QueueDependencies(child, pending);
            }
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                QueueDependencies(property.Value, pending);
            }
        }
    }

    private void CopyInputs(IProjectStore source, IProjectStore copy)
    {
        CopyFile(source.ProjectFile, copy.ProjectFile);
        foreach (var file in new[] { "project.import.bin" })
        {
            if (File.Exists(source.PathFor(file)))
            {
                CopyFile(source.PathFor(file), copy.PathFor(file));
            }
        }

        foreach (var folder in new[] { "sources", "previews" })
        {
            CopyDirectory(source.PathFor(folder), copy.PathFor(folder));
        }

        foreach (var folder in new[] { "artifacts", "runs", "revisions" })
        {
            Directory.CreateDirectory(copy.PathFor(folder));
        }
    }

    private void CopyRuns(IProjectStore source, IProjectStore copy, HashSet<string> selected, ProjectData project)
    {
        if (selected.Count == 0)
        {
            return;
        }

        foreach (var summary in source.ListRuns().OrderBy(run => run.Created))
        {
            var run = source.GetRun(summary.Id);
            var retained = run.Artifacts.Where(entry => selected.Contains(entry.Value)).ToDictionary();
            if (retained.Count == 0)
            {
                continue;
            }

            var complete = run.Status == "completed" && run.Artifacts.All(entry => retained.ContainsKey(entry.Key));
            run.Artifacts = retained;
            run.Snapshot.Id = project.Id;
            run.Snapshot.Name = project.Name;
            run.Status = complete ? "completed" : "cancelled";
            run.Progress = null;
            run.ProcessingMetadataFile = null;
            run.Error = complete ? null : "Copied with selected results. Process again to build missing stages.";
            copy.SaveRun(run);
        }
    }

    private void CopyDirectory(string source, string destination)
    {
        var directory = new DirectoryInfo(source);
        RejectLink(directory);
        Directory.CreateDirectory(destination);
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            RejectLink(entry);
            var target = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo)
            {
                CopyDirectory(entry.FullName, target);
            }
            else
            {
                CopyFile(entry.FullName, target);
            }
        }
    }

    private void CopyFile(string source, string destination)
    {
        RejectLink(new FileInfo(source));
        File.Copy(source, destination);
    }

    private void RejectLink(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new EchoException("Project copying cannot include symbolic links: " + entry.FullName, 2);
        }
    }
}
