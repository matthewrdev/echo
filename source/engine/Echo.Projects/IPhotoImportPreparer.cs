using Echo.Models;

namespace Echo.Projects;

public interface IPhotoImportPreparer
{
    IEnumerable<PreparedPhotoImport> Prepare(IProjectPaths store, IReadOnlyList<PhotoImportEntry> entries,
        IReadOnlyDictionary<string, Photo> knownPhotos, IReadOnlyDictionary<string, string>? verifiedHashes);
}
