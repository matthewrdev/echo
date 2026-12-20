using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;

namespace Echo.Cli.Commands.Configuration;

public sealed class GpsPolygonsCommand : ICliCommand
{
    private readonly IProjectStoreFactory storeFactory;
    private readonly ICommandOutput output;
    private readonly IJsonCodec jsonCodec;

    public GpsPolygonsCommand(IProjectStoreFactory storeFactory, ICommandOutput output, IJsonCodec jsonCodec)
    {
        this.storeFactory = storeFactory;
        this.output = output;
        this.jsonCodec = jsonCodec;
    }

    public IReadOnlyCollection<string> Names => ["gps-polygons"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("gps-polygons list",
            "--project PATH gps-polygons list",
            "List the default artefact's effective output clips."),
        new("gps-polygons import",
            "--project PATH gps-polygons import FILE",
            "Update shared geographic polygons by ID and replace the default artefact's clipping filters with a JSON array of objects with id, mode (include or exclude) and vertices (latitude and longitude in degrees). Use [] to clear clipping while retaining shared polygons.")
    ];

    public int Execute(Arguments args)
    {
        var store = storeFactory.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        switch (args.Word(1, ""))
        {
            case "list":
                var current = store.Load();
                var artifact = ProjectArtifactSelection.Resolve(current, null);
                current.Settings = artifact.Settings ?? current.Settings;
                ProjectArtifactSelection.ApplyPolygon(current, artifact);
                output.Write(current.Settings.GpsPolygons ?? []);
                return 0;
            case "import":
                var polygons = jsonCodec.Read<List<GpsPolygon>>(args.RequiredWord(2));
                GpsPolygonValidation.ValidateAll(polygons);
                var project = store.Edit(data => ReplaceClips(data, polygons));
                output.Write(new
                {
                    project.Id,
                    project.Revision
                });
                return 0;
            default:
                throw new EchoException("Unknown gps-polygons action. Use --help.", 2);
        }
    }

    private void ReplaceClips(ProjectData project, List<GpsPolygon> polygons)
    {
        var catalog = project.Catalog;
        var artifact = catalog.Artifacts.Single(item => item.Id == "default");
        // Adding a shared boundary must not expand another legacy artefact's implicit selection.
        foreach (var other in catalog.Artifacts.Where(item => item.GeoPolygonIds == null && item != artifact))
        {
            other.GeoPolygonIds = catalog.GeoPolygons.Select(item => item.Id).ToList();
        }

        foreach (var polygon in polygons)
        {
            var saved = catalog.GeoPolygons.SingleOrDefault(item => item.Id == polygon.Id);
            if (saved == null)
            {
                saved = new ProjectGeoPolygon { Id = polygon.Id, Name = "Map area " + (catalog.GeoPolygons.Count + 1) };
                catalog.GeoPolygons.Add(saved);
            }

            saved.Vertices = polygon.Vertices.ToList();
        }

        artifact.Filters.RemoveAll(filter => filter.Kind == "clip");
        artifact.UsesClipFilters = true;
        artifact.GeoPolygonIds = [];
        foreach (var group in polygons.GroupBy(item => item.Mode))
        {
            artifact.Filters.Add(new ProjectArtifactFilter
            {
                Kind = "clip",
                PolygonMode = group.Key == CropRegionMode.Include ? "include" : "exclude",
                PolygonIds = group.Select(item => item.Id).ToList()
            });
        }
    }
}
