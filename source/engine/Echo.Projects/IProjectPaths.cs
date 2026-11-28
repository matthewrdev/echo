namespace Echo.Projects;

public interface IProjectPaths
{
    string Root
    {
        get;
    }
    string PathFor(string relative);
}
