using Echo.Models;
using Echo.Pipeline.Artifacts;
using Echo.Projects;

namespace Echo.Cli.Commands.Projects;

public sealed class ProjectCommand : ICliCommand
{
    private readonly IProjectStoreFactory storeFactory;
    private readonly ICommandOutput output;
    private readonly IProjectManagementService management;
    private readonly IProjectCloneService cloning;
    private readonly IProjectLayoutMigrator layout;
    private readonly IArtifactStorageService storage;

    public ProjectCommand(IProjectStoreFactory storeFactory, ICommandOutput output, IProjectManagementService management,
        IProjectCloneService cloning, IProjectLayoutMigrator layout, IArtifactStorageService storage)
    {
        this.storeFactory = storeFactory;
        this.output = output;
        this.management = management;
        this.cloning = cloning;
        this.layout = layout;
        this.storage = storage;
    }

    public IReadOnlyCollection<string> Names => ["project"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("project init",
            "project init PATH [--name NAME]",
            "Create an Echo project."),
        new("project migrate-layout",
            "--project PATH project migrate-layout [--folder-name NAME]",
            "Move a legacy project to a normal folder containing a named .echo file."),
        new("project info",
            "--project PATH project info",
            "Read the project and its current revision."),
        new("project rename",
            "--project PATH project rename --name NAME [--rename-folder]",
            "Change the project display name and optionally rename its folder in place."),
        new("project delete",
            "--project PATH project delete --confirm PROJECT_ID",
            "Delete the project after confirming its ID."),
        new("project archive",
            "--project PATH project archive --name NAME [--run RUN_ID]",
            "Copy originals, settings, exports and their dependencies into a sibling project. The source is unchanged."),
        new("project clone",
            "--project PATH project clone --name NAME [--artifacts PATH,PATH]",
            "Copy photos and settings into a new sibling project, including selected artifacts and their dependencies."),
    ];

    public int Execute(Arguments arguments)
    {
        var action = arguments.Word(1, "");
        if (action == "init")
        {
            var created = storeFactory.Open(arguments.RequiredWord(2));
            created.Init(arguments.Get("name", null));
            WriteProject(created);
            return 0;
        }

        var project = storeFactory.Open(arguments.Get("project", null)
            ?? throw new EchoException("--project PATH is required.", 2));
        switch (action)
        {
            case "migrate-layout":
                output.Write(new
                {
                    project = layout.Migrate(project, arguments.Get("folder-name", null))
                });
                return 0;
            case "info":
                output.Write(project.Load());
                return 0;
            case "rename":
                output.Write(management.Rename(project, arguments.Get("name", null)
                    ?? throw new EchoException("--name NAME is required.", 2), arguments.Options.ContainsKey("rename-folder")));
                return 0;
            case "delete":
                management.Delete(project, arguments.Get("confirm", null)
                    ?? throw new EchoException("--confirm PROJECT_ID is required.", 2));
                output.Write(new
                {
                    deleted = project.Root
                });
                return 0;
            case "archive":
                var runId = arguments.Get("run", null);
                var exports = storage.Inspect(project).Artifacts
                    .Where(item => item.Stage == "export" && (runId == null || item.Runs.Contains(runId)))
                    .Select(item => item.Path).ToList();
                if (exports.Count == 0)
                {
                    throw new EchoException("No matching exports. Use project clone for an inputs-only copy.", 2);
                }

                output.Write(cloning.Clone(project, arguments.Get("name", null)
                    ?? throw new EchoException("--name NAME is required.", 2), exports));
                return 0;
            case "clone":
                output.Write(cloning.Clone(project, arguments.Get("name", null)
                    ?? throw new EchoException("--name NAME is required.", 2),
                    (arguments.Get("artifacts", "") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)));
                return 0;
            default:
                throw new EchoException("Expected project init, info, rename, clone, archive or delete. Use --help.", 2);
        }
    }

    private void WriteProject(IProjectStore project)
    {
        output.Write(new
        {
            project = project.ProjectFile,
            data = project.Load()
        });
    }
}
