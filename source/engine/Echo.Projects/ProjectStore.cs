using Echo.Models;
using Echo.Infrastructure;
using Echo.Storage.Journals;

namespace Echo.Projects;

/// <summary>Owns photo import, manifest updates and run storage within one project directory.</summary>
public sealed class ProjectStore : IProjectStore
{
    private const string ImportJournalFile = "project.import.bin";

    private readonly IFileOperations fileOperations;
    private readonly IPhotoImportPreparer preparer;
    private readonly ProjectSnapshotCodec snapshots = new();
    private readonly ProjectImportRecordCodec imports = new();
    private readonly BinaryJournalReader<ProjectImportRecord> importReader;
    private readonly ProjectRunStore runs;

    public ProjectStore(ProjectLocation location,
        IFileOperations fileOperations,
        IJsonCodec jsonCodec,
        IPhotoImportPreparer preparer)
    {
        Root = location.Root;
        ProjectFile = location.ProjectFile;
        importReader = new BinaryJournalReader<ProjectImportRecord>(imports);
        this.fileOperations = fileOperations;
        runs = new ProjectRunStore(this, fileOperations, jsonCodec, snapshots);
        this.preparer = preparer;
    }

    public string Root
    {
        get;
    }

    public string ProjectFile
    {
        get;
    }

    public string PathFor(string relative) => Path.Combine(Root, relative);

    public ProjectData Load()
    {
        if (!File.Exists(ProjectFile))
        {
            throw new EchoException("Not an Echo project. Run project init first.");
        }

        using var journal = importReader.OpenRead(PathFor(ImportJournalFile));
        var data = snapshots.Read(ProjectFile);
        if (data.SchemaVersion != 1)
        {
            throw new EchoException("Unsupported project schema.");
        }

        if (journal != null)
        {
            ReplayImport(data, journal);
        }

        return data;
    }

    private void ReplayImport(ProjectData data, FileStream journal)
    {
        var photos = data.Images.ToDictionary(photo => photo.Id);
        foreach (var record in importReader.Read(journal))
        {
            if (record.Revision <= data.Revision)
            {
                continue;
            }

            if (record.Revision != data.Revision + 1)
            {
                throw new InvalidDataException("Project import journal revisions are out of order.");
            }

            if (record.Photo is { } photo)
            {
                photos.Add(photo.Id, photo);
                data.Images.Add(photo);
            }
            else if (record.PhotoId is { } id && record.Set is { } set && photos.TryGetValue(id, out var existing))
            {
                existing.Sets.Add(set);
            }
            else
            {
                throw new InvalidDataException("Invalid project import journal record.");
            }

            data.Revision = record.Revision;
        }
    }

    public void Init(string? name = null)
    {
        Directory.CreateDirectory(Root);
        using var gate = Lock("edit");
        var existingSnapshot = File.Exists(PathFor("project.bin")) || File.Exists(PathFor("project.json"));
        var existingProjectFile = Directory.EnumerateFiles(Root).Any(file => file.EndsWith(".echo", StringComparison.OrdinalIgnoreCase));
        if (existingSnapshot || existingProjectFile)
        {
            throw new EchoException("Project already exists.");
        }

        foreach (var folder in new[]
        {
            "sources",
            "previews",
            "artifacts",
            "runs",
            "revisions"
        }
        )
        {
            Directory.CreateDirectory(PathFor(folder));
        }

        var project = new ProjectData
        {
            Name = name ?? Path.GetFileNameWithoutExtension(ProjectFile),
            Settings = ProjectSettingsDefaults.Create()
        };

        fileOperations.AtomicWrite(ProjectFile, stream => snapshots.Write(stream, project));
    }

    public FileStream Lock(string name)
    {
        try
        {
            return new FileStream(PathFor($".{name}.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new EchoException($"Project {name} is busy. Retry after the other operation finishes.", 6);
        }
    }

    public ProjectData Edit(Action<ProjectData> action)
    {
        using var gate = Lock("edit");
        var data = Load();
        action(data);
        data.Revision++;
        SaveProject(data);
        return data;
    }

    public List<Photo> Import(string directory, string set, int limit, Action<object>? progress = null)
    {
        using var importLease = Lock("import");
        if (!Directory.Exists(directory))
        {
            throw new EchoException("Image directory does not exist.");
        }

        var entries = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(IsSupportedPhoto)
            .Order(StringComparer.Ordinal)
            .Take(limit)
            .Select(path => new PhotoImportEntry(path, set))
            .ToArray();
        return ImportEntries(entries, progress);
    }

    public List<Photo> Import(IReadOnlyList<PhotoImportEntry> entries, Action<object>? progress = null)
    {
        using var importLease = Lock("import");
        foreach (var entry in entries)
        {
            var valid = entry != null && !string.IsNullOrWhiteSpace(entry.Set)
                && entry.Path != null && Path.IsPathFullyQualified(entry.Path) && IsSupportedPhoto(entry.Path);
            if (!valid || !File.Exists(entry?.Path))
            {
                throw new EchoException($"Invalid or missing photo in import manifest: {entry?.Path}", 2);
            }
        }

        return ImportEntries(entries, progress);
    }

    public IReadOnlyList<Photo> ImportVerified(string projectId, IReadOnlyList<VerifiedPhotoImport> photos)
    {
        using var importLease = Lock("import");
        var entries = photos.Select(photo => photo.Entry).ToArray();
        var hashes = photos.ToDictionary(photo => photo.Entry.Path, photo => photo.Sha256);
        return ImportEntries(entries, null, projectId, hashes);
    }

    private bool IsSupportedPhoto(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".tif" or ".tiff" or ".heic" or ".heif";
    }

    private List<Photo> ImportEntries(IReadOnlyList<PhotoImportEntry> entries, Action<object>? progress,
        string? expectedProjectId = null, IReadOnlyDictionary<string, string>? verifiedHashes = null)
    {
        if (entries.Count == 0)
        {
            throw new EchoException("No supported photos found.");
        }

        using var gate = Lock("edit");
        var project = Load();
        if (expectedProjectId != null && project.Id != expectedProjectId)
        {
            throw new EchoException("The destination project changed. Close the receiver and pair again.", 6);
        }

        var journalPath = PathFor(ImportJournalFile);
        var needsSnapshot = File.Exists(journalPath);
        var added = new List<Photo>();
        var knownPhotos = project.Images.DistinctBy(photo => photo.Hash).ToDictionary(photo => photo.Hash);
        var journal = new BinaryJournal<ProjectImportRecord>(journalPath, imports);
        var skipped = 0;
        var appendFailed = false;
        try
        {
            progress?.Invoke(new PhotoImportProgress("imageImportStarted", 0, 0, entries.Count, 0));
            var index = -1;
            foreach (var prepared in preparer.Prepare(this, entries, knownPhotos, verifiedHashes))
            {
                index++;
                var path = prepared.Entry.Path;
                var set = prepared.Entry.Set;
                var hash = prepared.Hash;
                if (knownPhotos.TryGetValue(hash, out var existing))
                {
                    if (!existing.Sets.Contains(set))
                    {
                        Append(new ProjectImportRecord { Revision = project.Revision + 1, PhotoId = existing.Id, Set = set });
                        project.Revision++;
                        existing.Sets.Add(set);
                        needsSnapshot = true;
                    }

                    skipped++;
                    progress?.Invoke(new PhotoImportProgress("imageImportSkipped", added.Count, index + 1, entries.Count,
                        skipped, existing.Id, Path.GetFileName(path)));
                    continue;
                }

                var image = prepared.Image!;
                foreach (var file in new[] { image.Source, image.Preview, PhotoSourcePaths.Original(image) })
                {
                    var destination = PathFor(file);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Move(Path.Combine(prepared.Directory, file), destination, overwrite: true);
                }

                Append(new ProjectImportRecord { Revision = project.Revision + 1, Photo = image });
                project.Revision++;
                project.Images.Add(image);
                knownPhotos.Add(hash, image);
                needsSnapshot = true;
                added.Add(image);
                progress?.Invoke(new PhotoImportProgress("imageImported", added.Count, index + 1, entries.Count,
                    skipped, image.Id, image.Name));
            }
        }
        finally
        {
            journal.Dispose();
            if (needsSnapshot && !appendFailed)
            {
                SaveProject(project);
            }
            else if (!appendFailed && new FileInfo(journalPath).Length == sizeof(uint))
            {
                File.Delete(journalPath);
            }
        }

        // A receiver needs a receipt for each request, including retries of existing images.
        return verifiedHashes == null ? added : entries.Select(entry => knownPhotos[verifiedHashes[entry.Path]]).ToList();

        void Append(ProjectImportRecord record)
        {
            try
            {
                journal.Append(record);
            }
            catch
            {
                appendFailed = true;
                throw;
            }
        }
    }

    private void SaveProject(ProjectData data)
    {
        fileOperations.AtomicWrite(PathFor($"revisions/{data.Revision:D6}.bin"), stream => snapshots.Write(stream, data));
        fileOperations.AtomicWrite(ProjectFile, stream => snapshots.Write(stream, data));
        File.Delete(PathFor(ImportJournalFile));
    }

    public void AddHints(List<Hint> hints) => Edit(project => ProjectHintEditor.Apply(project, hints));

    public IReadOnlyList<RunSummary> ListRuns() => runs.ListRuns();

    public void SaveRun(RunData run) => runs.SaveRun(run);

    public RunData GetRun(string id = "latest") => runs.GetRun(id);
}
