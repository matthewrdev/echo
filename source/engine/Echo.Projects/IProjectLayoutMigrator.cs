namespace Echo.Projects;

public interface IProjectLayoutMigrator
{
    string Migrate(IProjectStore store, string? folderName = null);
}
