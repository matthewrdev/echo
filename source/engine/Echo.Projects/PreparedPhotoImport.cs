using Echo.Models;

namespace Echo.Projects;

public sealed record PreparedPhotoImport(PhotoImportEntry Entry, string Hash, string Directory, Photo? Image);
