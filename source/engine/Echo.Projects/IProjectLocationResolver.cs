namespace Echo.Projects;

public interface IProjectLocationResolver
{
    ProjectLocation Resolve(string path);
}
