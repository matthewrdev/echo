using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;
using Echo.Texturing;

namespace Echo.Cli.Commands.Geography;

internal sealed class GeographicRunModelSource : IGeographicRunModelSource
{
    private readonly IJsonCodec json;

    public GeographicRunModelSource(IJsonCodec json)
    {
        this.json = json;
    }

    public GeographicModelSource? Resolve(IProjectStore store, RunData run, GeoPosition origin)
    {
        if (run.Artifacts.TryGetValue("export", out var export))
        {
            return new GeographicModelSource(store.PathFor(export + "/cliff.glb"), origin);
        }

        if (!run.Artifacts.TryGetValue("mesh", out var mesh))
        {
            return null;
        }

        var surface = store.PathFor(mesh + "/mesh.json");
        if (!run.Artifacts.TryGetValue("texture", out var texture))
        {
            return new GeographicModelSource(surface, origin);
        }

        var report = json.Read<TextureResult>(store.PathFor(texture + "/texture.json"));
        return new GeographicModelSource(store.PathFor(texture + "/" + report.MeshFile), origin,
            store.PathFor(texture + "/" + report.UvsFile), store.PathFor(texture + "/atlas.jpg"));
    }
}
