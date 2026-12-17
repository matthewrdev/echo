using Echo.Models;

namespace Echo.Projects;

internal sealed record PreparedPhotoImport(PhotoImportEntry Entry, string Hash, string Directory, Photo? Image);
