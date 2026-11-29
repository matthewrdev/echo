namespace Echo.Projects;

public interface IProjectCloneService
{
    ProjectCloneResult Clone(IProjectStore source, string name, IReadOnlyCollection<string> artifacts);
}
