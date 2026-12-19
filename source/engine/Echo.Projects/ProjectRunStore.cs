using Echo.Models;
using Echo.Infrastructure;
using Echo.Storage.Journals;

namespace Echo.Projects;

internal sealed class ProjectRunStore
{
    private readonly RunProgressCodec progressSnapshots = new();
    private readonly IProjectPaths paths;
    private readonly IFileOperations fileOperations;
    private readonly IJsonCodec jsonCodec;
    private readonly ProjectSnapshotCodec snapshots;

    public ProjectRunStore(IProjectPaths paths,
        IFileOperations fileOperations,
        IJsonCodec jsonCodec,
        ProjectSnapshotCodec snapshots)
    {
        this.paths = paths;
        this.fileOperations = fileOperations;
        this.jsonCodec = jsonCodec;
        this.snapshots = snapshots;
    }

    public IReadOnlyList<RunSummary> ListRuns()
    {
        var directory = paths.PathFor("runs");
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, "run.json", SearchOption.AllDirectories)
            .Select(jsonCodec.Read<StoredRunState>)
            .OrderByDescending(run => run.Created)
            .Select(run => new RunSummary { Id = run.Id, Status = run.Status, Target = run.Target, Created = run.Created })
            .ToArray();
    }

    public void SaveRun(RunData run)
    {
        var directory = paths.PathFor($"runs/{run.Id}");
        var snapshotPath = Path.Combine(directory, "snapshot.bin");
        if (!File.Exists(snapshotPath))
        {
            fileOperations.AtomicWrite(snapshotPath, stream => snapshots.Write(stream, run.Snapshot));
        }

        fileOperations.AtomicJson(Path.Combine(directory, "run.json"), new StoredRunState(run));
    }

    public RunData GetRun(string id = "latest")
    {
        if (id == "latest")
        {
            var file = Directory.GetFiles(paths.PathFor("runs"), "run.json", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            return file == null ? throw new EchoException("No runs yet.") : ReadRun(file);
        }

        if (!Guid.TryParseExact(id, "N", out _))
        {
            throw new EchoException("Invalid run ID.", 2);
        }

        return ReadRun(paths.PathFor($"runs/{id}/run.json"));
    }

    private RunData ReadRun(string path)
    {
        var state = jsonCodec.Read<StoredRunState>(path);
        var directory = Path.GetDirectoryName(path)!;
        var run = state.WithSnapshot(snapshots.Read(Path.Combine(directory, "snapshot.bin")));
        if (run.Status == "running")
        {
            try
            {
                var progress = progressSnapshots.Read(Path.Combine(directory, "progress.bin"));
                if (run.Progress == null || progress.Updated >= run.Progress.Updated)
                {
                    run.Progress = progress;
                }
            }
            catch (FileNotFoundException)
            {
                // A run checkpoint includes progress and supersedes the sidecar.
            }
        }

        return run;
    }
}
