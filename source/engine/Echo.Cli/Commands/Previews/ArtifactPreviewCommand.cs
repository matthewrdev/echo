using Echo.Handoff;
using Echo.Models;
using Echo.Pipeline.Filtering;
using Echo.Projects;

namespace Echo.Cli.Commands.Previews;

public sealed class ArtifactPreviewCommand : ICliCommand
{
    private readonly IProjectStoreFactory stores;
    private readonly IArtifactInputFilter filters;
    private readonly IHandoffTerrain terrain;
    private readonly ICommandOutput output;

    public ArtifactPreviewCommand(IProjectStoreFactory stores, IArtifactInputFilter filters,
        IHandoffTerrain terrain, ICommandOutput output)
    {
        this.stores = stores;
        this.filters = filters;
        this.terrain = terrain;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["artifact-preview"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("artifact-preview", "--project PATH artifact-preview --artifact ID [--source DEM_ID]",
            "Preview enabled inputs and filter counts for a new run, or read a DEM grid over the artefact.")
    ];

    public int Execute(Arguments args)
    {
        var store = stores.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        var project = store.Load();
        var artifact = ProjectArtifactSelection.Resolve(project, args.Get("artifact", null));
        if (args.Get("source", null) is { } source)
        {
            output.Write(terrain.Export(store.Root, project.Id, source, "artifact-" + artifact.Id, CancellationToken.None));
            return 0;
        }

        ProjectArtifactSelection.ApplyImages(project, artifact);
        var initial = project.Images.Count(photo => photo.Enabled);
        var steps = new List<FilterPreviewStep>();
        filters.Apply(project, artifact, store.Root, CancellationToken.None,
            (id, count) => steps.Add(new FilterPreviewStep(id, count)));
        output.Write(new
        {
            project.Revision,
            Initial = initial,
            Steps = steps,
            Included = project.Images.Where(photo => photo.Enabled).Select(photo => photo.Id).ToArray()
        });
        return 0;
    }
}
