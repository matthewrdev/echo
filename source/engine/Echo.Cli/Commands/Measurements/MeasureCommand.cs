using Echo.Infrastructure;
using Echo.Measurements;
using Echo.Models;
using Echo.Projects;

namespace Echo.Cli.Commands.Measurements;

internal sealed class MeasureCommand : ICliCommand
{
    private readonly IProjectStoreFactory stores;
    private readonly IJsonCodec json;
    private readonly ICommandOutput output;

    public MeasureCommand(IProjectStoreFactory stores, IJsonCodec json, ICommandOutput output)
    {
        this.stores = stores;
        this.json = json;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["measure"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("measure volume", "--project PATH measure volume [--run RUN_ID] [--surface model|hull]",
            "Measure the saved visible model by default, or explicitly select its retained inferred hull. Open or inconsistent meshes have no volume. An inferred hull includes generated closure, not only photographed surfaces. Unscaled reconstructions use model units.")
    ];

    public int Execute(Arguments arguments)
    {
        var invalidAction = arguments.Words.Count != 2 || arguments.RequiredWord(1) != "volume";
        var invalidOptions = arguments.Options.Keys.Any(key => key is not ("project" or "run" or "surface" or "json"));
        if (invalidAction || invalidOptions)
        {
            throw new EchoException("Use measure volume --run RUN_ID [--surface model|hull].", 2);
        }

        var surface = arguments.Get("surface", "model");
        if (surface is not ("model" or "hull"))
        {
            throw new EchoException("Choose --surface model or --surface hull.", 2);
        }

        var root = arguments.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2);
        var store = stores.Open(root);
        var run = store.GetRun(arguments.Get("run", "latest")!);
        if (!run.Artifacts.TryGetValue("mesh", out var mesh))
        {
            throw new EchoException("A completed mesh is required for volume measurement.", 2);
        }

        var source = mesh + (surface == "hull" ? "/hull.json" : "/mesh.json");
        if (!File.Exists(store.PathFor(source)))
        {
            var message = surface == "hull"
                ? "This saved run has no retained measurement hull. Enable Keep measurement hull and process Mesh again, or choose --surface model."
                : "The saved model mesh is unavailable.";
            throw new EchoException(message, 2);
        }

        var metric = false;
        if (run.Artifacts.TryGetValue("alignment", out var alignment))
        {
            var scene = json.Read<ReconstructionOverview>(store.PathFor(alignment + "/scene.json"));
            metric = scene.Origin != null && !scene.Frame.Contains("arbitrary", StringComparison.OrdinalIgnoreCase);
        }

        var result = MeshMeasurements.Measure(json.Read<Surface>(store.PathFor(source)));
        output.Write(result with
        {
            RunId = run.Id,
            LengthUnit = metric ? "metres" : "model units",
            SurfaceKind = surface == "hull" ? "inferredHull" : "model",
            SourceArtifact = source,
            VolumeDefinition = result.VolumeDefinition + (surface == "hull"
                ? " This is an inferred measurement hull retained before support-distance and visibility filtering. Its generated back, bottom and other unobserved closure are assumptions, not measured surfaces. Explicit crop cuts remain open."
                : " Measures the saved visible model, including any supported inferred surface repairs; no separate closure is substituted.")
        });
        return 0;
    }
}
