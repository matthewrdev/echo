using Echo.Models;

namespace Echo.Projects;

public sealed record PreparedPhotoImport(PhotoImportEntry Entry, string Hash, string Directory, Photo? Image)
{
    internal static string OriginalPath(string id, string path) => $"sources/{id}.original{Path.GetExtension(path).ToLowerInvariant()}";
}
