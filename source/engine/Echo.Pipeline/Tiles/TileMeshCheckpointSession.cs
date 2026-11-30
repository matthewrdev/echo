using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.Runs;
using Echo.Tiling;

namespace Echo.Pipeline.Tiles;

internal sealed class TileMeshCheckpointSession : ITileBuildCheckpoint
{
    private readonly RunContext context;
    private readonly string source;
    private readonly string destination;
    private readonly IFileOperations files;
    private readonly IJsonCodec json;
    private readonly ICheckpointPayloadCopier payloads;
    private readonly Action<string, string, Surface> write;

    public TileMeshCheckpointSession(RunContext context, string source, string destination,
        IFileOperations files, IJsonCodec json, ICheckpointPayloadCopier payloads,
        Action<string, string, Surface> write)
    {
        this.context = context;
        this.source = source;
        this.destination = destination;
        this.files = files;
        this.json = json;
        this.payloads = payloads;
        this.write = write;
    }

    public TileGeometrySummary Build(string id, int triangleBudget, Func<Action<Surface>, TileGeometrySummary> generate)
    {
        var inputs = new Dictionary<string, object?>
        {
            ["source"] = source,
            ["id"] = id,
            ["triangleBudget"] = triangleBudget
        };
        var artifact = context.Build("mesh-tile", inputs, directory =>
        {
            var summary = generate(mesh => write(id, directory, mesh));
            files.AtomicJson(Path.Combine(directory, "tile.geometry.json"), summary);
        }, algorithmVersion: "echo-tile-geometry5-sharpness", sources: [source]);
        var path = context.Store.PathFor(artifact);
        payloads.Copy(path, Path.Combine(destination, "tiles", id), context.Cancellation);
        return json.Read<TileGeometrySummary>(Path.Combine(path, "tile.geometry.json"));
    }
}
