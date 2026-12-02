using Echo.Infrastructure;
using Echo.Projects;

namespace Echo.Validation;

public sealed class ValidationInputs : IValidationInputs
{
    private readonly IJsonCodec json;
    private readonly IFileOperations files;
    private readonly IProjectStoreFactory stores;
    private readonly IPinnedProjectValidationInputs pinnedProjects;

    public ValidationInputs(IJsonCodec json, IFileOperations files, IProjectStoreFactory stores, IPinnedProjectValidationInputs pinnedProjects)
    {
        this.json = json;
        this.files = files;
        this.stores = stores;
        this.pinnedProjects = pinnedProjects;
    }

    public IProjectStore Prepare(ReconstructionCase fixture, string assets, string output, CancellationToken cancellation)
    {
        var dataset = ValidationPaths.ContainedPath(assets, fixture.Dataset);
        var manifestMode = !string.IsNullOrEmpty(fixture.PhotoManifestSha256);
        var projectMode = !string.IsNullOrEmpty(fixture.ProjectSnapshotSha256);
        if (manifestMode == projectMode)
        {
            throw new InvalidDataException("Pin either a source photo manifest or a project snapshot, but not both.");
        }

        var selected = fixture.PhotoHashes.ToHashSet(StringComparer.Ordinal);
        var validHashes = selected.All(hash => hash.Length == 64 && hash.All(Uri.IsHexDigit));
        var completeSelection = selected.Count >= 3 && selected.Count == fixture.PhotoHashes.Count;
        if (!completeSelection || !validHashes)
        {
            throw new InvalidDataException("A fixture requires at least three distinct SHA-256 original photo hashes.");
        }

        if (projectMode)
        {
            return pinnedProjects.Prepare(fixture, dataset, output, cancellation);
        }

        var manifestPath = Path.Combine(dataset, "source-photos.json");
        if (files.HashFile(manifestPath) != fixture.PhotoManifestSha256)
        {
            throw new InvalidDataException("Source photo manifest changed; review the fixture before accepting new inputs.");
        }

        var manifest = json.Read<ValidationPhotoManifest>(manifestPath);
        var photos = manifest.Photos.Where(photo => selected.Contains(photo.Sha256)).ToArray();
        if (photos.Length != selected.Count || photos.Select(photo => photo.Sha256).Distinct().Count() != selected.Count)
        {
            throw new InvalidDataException("The manifest does not contain exactly one original for every selected hash.");
        }

        // Stage only the pinned originals; preserve relative names and import ordering.
        var staging = Path.Combine(output, "inputs");
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var photo in photos)
            {
                cancellation.ThrowIfCancellationRequested();
                var source = ValidationPaths.ContainedPath(Path.Combine(dataset, "photos"), photo.File);
                var destination = ValidationPaths.ContainedPath(staging, photo.File);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, false);
                if (new FileInfo(destination).Length != photo.Bytes || files.HashFile(destination) != photo.Sha256)
                {
                    throw new InvalidDataException($"Original photo failed checksum verification: {photo.File}.");
                }
            }

            var store = stores.Open(Path.Combine(output, "model.echo"));
            store.Init(fixture.Name);
            store.Import(staging, fixture.Dataset, int.MaxValue);
            var project = store.Load();
            if (!project.Images.Select(photo => photo.Hash).ToHashSet().SetEquals(selected))
            {
                throw new InvalidDataException("Import did not retain every pinned photograph.");
            }

            store.Edit(data => data.Settings = json.Clone(fixture.Settings));
            return store;
        }
        finally
        {
            Directory.Delete(staging, true);
        }
    }
}
