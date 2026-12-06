using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.DepthEstimation;
using Echo.Projects;

namespace Echo.Cli.Commands.Projects;

public sealed class DepthRangeCommand : ICliCommand
{
    private readonly IProjectStoreFactory stores;
    private readonly IDepthRangePreviewService previews;
    private readonly IJsonCodec json;
    private readonly ICommandOutput output;

    public DepthRangeCommand(IProjectStoreFactory stores, IDepthRangePreviewService previews, IJsonCodec json, ICommandOutput output)
    {
        this.stores = stores;
        this.previews = previews;
        this.json = json;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["depth-range"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("depth-range", "--project PATH depth-range [--run RUN_ID] [--settings FILE]",
            "Estimate per-photo depth search bounds from a saved alignment without processing images or changing the project.")
    ];

    public int Execute(Arguments args)
    {
        var store = stores.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        var settingsPath = args.Get("settings", null);
        var settings = settingsPath == null ? null : json.Read<Settings>(settingsPath);
        output.Write(previews.Estimate(store, args.Get("run", "latest")!, settings, CancellationToken.None));
        return 0;
    }
}
