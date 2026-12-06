using Echo.Infrastructure;
using Echo.Projects;

namespace Echo.Validation;

public sealed class PinnedProjectValidationInputs : IPinnedProjectValidationInputs
{
    private readonly IJsonCodec json;
    private readonly IFileOperations files;
    private readonly IProjectStoreFactory stores;

    public PinnedProjectValidationInputs(IJsonCodec json, IFileOperations files, IProjectStoreFactory stores)
    {
        this.json = json;
        this.files = files;
        this.stores = stores;
    }

    public IProjectStore Prepare(ReconstructionCase fixture, string dataset, string output, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var original = stores.Open(dataset);
        dataset = original.Root;
        RejectPendingImports(dataset);
        var snapshot = original.ProjectFile;
        if (files.HashFile(snapshot) != fixture.ProjectSnapshotSha256)
        {
            throw new InvalidDataException("Project snapshot changed; review the fixture before accepting new inputs.");
        }

        var root = Path.Combine(output, "model");
        if (Directory.Exists(root) || File.Exists(root))
        {
            throw new IOException("Validation requires a fresh project directory without saved checkpoints.");
        }

        Directory.CreateDirectory(root);
        try
        {
            CopyPinned(snapshot, Path.Combine(root, "model.echo"), fixture.ProjectSnapshotSha256!, cancellation);
            // Load only the copy. Reading the original through a project store
            // would allow an unpinned import journal to alter the selected inputs.
            var store = stores.Open(root);
            var project = store.Load();
            var selected = fixture.PhotoHashes.ToHashSet(StringComparer.Ordinal);
            var photos = project.Images.Where(photo => selected.Contains(photo.Hash)).ToList();
            var completeSelection = photos.Count == selected.Count
                && photos.Select(photo => photo.Hash).Distinct(StringComparer.Ordinal).Count() == selected.Count
                && photos.Select(photo => photo.Id).Distinct(StringComparer.Ordinal).Count() == selected.Count;
            if (!completeSelection)
            {
                throw new InvalidDataException("The project does not contain exactly one photograph for every selected hash.");
            }

            foreach (var photo in photos)
            {
                cancellation.ThrowIfCancellationRequested();
                var source = ValidationPaths.ContainedPath(dataset, photo.Source);
                var destination = ValidationPaths.ContainedPath(root, photo.Source);
                var hash = string.IsNullOrEmpty(photo.SourceHash) ? photo.Hash : photo.SourceHash;
                CopyPinned(source, destination, hash, cancellation);
                if (!string.IsNullOrEmpty(photo.Preview) && photo.Preview != photo.Source)
                {
                    var preview = ValidationPaths.ContainedPath(dataset, photo.Preview);
                    CopyPinned(preview, ValidationPaths.ContainedPath(root, photo.Preview), files.HashFile(preview), cancellation);
                }
            }

            RejectPendingImports(dataset);
            if (files.HashFile(snapshot) != fixture.ProjectSnapshotSha256)
            {
                throw new InvalidDataException("Project snapshot changed while preparing validation inputs.");
            }

            store.Edit(data =>
            {
                data.Images = photos;
                data.Settings = json.Clone(fixture.Settings);
            });
            return store;
        }
        catch
        {
            Directory.Delete(root, recursive: true);
            throw;
        }
    }

    private void RejectPendingImports(string dataset)
    {
        var journal = Path.Combine(dataset, "project.import.bin");
        if (File.Exists(journal) && new FileInfo(journal).Length > 0)
        {
            throw new InvalidDataException("Pinned project validation cannot use a nonempty project.import.bin. Save a consolidated snapshot and review its hash first.");
        }
    }

    private void CopyPinned(string source, string destination, string expectedHash, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (files.HashFile(source) != expectedHash)
        {
            throw new InvalidDataException($"Pinned input failed checksum verification: {Path.GetFileName(source)}.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, overwrite: false);
        if (files.HashFile(destination) != expectedHash)
        {
            throw new InvalidDataException($"Pinned input changed while copying: {Path.GetFileName(source)}.");
        }
    }
}
