using Echo.Models;
using Echo.Infrastructure;
using Echo.Projects;

namespace Echo.Cli.Commands.Configuration;

public sealed class ConfigurationCommand : ICliCommand
{
    private readonly IProjectStoreFactory storeFactory;
    private readonly ICommandOutput output;
    private readonly IJsonCodec jsonCodec;

    public ConfigurationCommand(IProjectStoreFactory storeFactory, ICommandOutput output, IJsonCodec jsonCodec)
    {
        this.storeFactory = storeFactory;
        this.output = output;
        this.jsonCodec = jsonCodec;
    }

    public IReadOnlyCollection<string> Names => ["config"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("config show",
            "--project PATH config show",
            "Read the project settings."),
        new("config import",
            "--project PATH config import FILE",
            "Replace project settings with validated JSON from a file."),
        new("config reset",
            "--project PATH config reset",
            "Restore new-project processing defaults and clear every artefact's settings override."),
    ];

    public int Execute(Arguments args)
    {
        var action = args.Word(1, "");
        var ndjson = args.IsNdjson;
        var store = storeFactory.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        store.Load();
        switch (action)
        {
            case "show":
                output.Write(store.Load().Settings);
                return 0;
            case "import":
                var settings = jsonCodec.Read<Settings>(args.RequiredWord(2));
                settings.Validate();
                WriteReceipt(store.Edit(p => p.Settings = settings));
                return 0;
            case "reset":
                if (args.Words.Count != 2)
                {
                    throw new EchoException("Expected config reset. Use --help.", 2);
                }

                WriteReceipt(ResetSettings(store));
                return 0;
            default:
                throw new EchoException("Unknown config action. Use --help.", 2);
        }
    }

    private ProjectData ResetSettings(IProjectStore store)
    {
        using var run = store.Lock("run");
        using var import = store.Lock("import");
        return store.Edit(project =>
        {
            project.Settings = ProjectSettingsDefaults.Create();
            foreach (var artifact in project.Catalog.Artifacts)
            {
                artifact.Settings = null;
            }
        });
    }

    private void WriteReceipt(ProjectData project)
    {
        output.Write(new
        {
            project.Id,
            project.Revision
        });
    }
}
