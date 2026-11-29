using Echo.Models;

namespace Echo.Projects;

public interface IProjectManagementService
{
    ProjectData Rename(IProjectStore store, string name);
    ProjectRenameResult Rename(IProjectStore store, string name, bool renameFolder);
    void Delete(IProjectStore store, string confirmation);
}
