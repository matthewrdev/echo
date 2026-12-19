using Echo.Models;

namespace Echo.Projects;

public static class PhotoSourcePaths
{
    public static string Original(Photo photo) =>
        $"sources/{photo.Id}.original{Path.GetExtension(photo.Name).ToLowerInvariant()}";
}
