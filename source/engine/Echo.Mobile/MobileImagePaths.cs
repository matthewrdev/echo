using Echo.Projects;

namespace Echo.Mobile;

public sealed class MobileImagePaths : IProjectPaths
{
    public MobileImagePaths(string root)
    {
        Root = Path.GetFullPath(root);
    }

    public string Root
    {
        get;
    }

    public string PathFor(string relative)
    {
        var path = Path.GetFullPath(Path.Combine(Root, relative));
        if (!path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Mobile image paths must stay inside the prepared capture.", nameof(relative));
        }

        return path;
    }
}
