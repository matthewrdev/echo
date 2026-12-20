using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;

namespace Echo.Cli.Commands.Projects;

public sealed class ProjectCatalogCommand : ICliCommand
{
    private readonly IProjectStoreFactory storeFactory;
    private readonly ICommandOutput output;
    private readonly IJsonCodec json;

    public ProjectCatalogCommand(IProjectStoreFactory storeFactory, ICommandOutput output, IJsonCodec json)
    {
        this.storeFactory = storeFactory;
        this.output = output;
        this.json = json;
    }

    public IReadOnlyCollection<string> Names => ["project-catalog"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("project-catalog list",
            "--project PATH project-catalog list",
            "List named artefacts, geographic polygons, terrain layers and DEM sources. All artefacts share the project's top-level images and image sets."),
        new("project-catalog import",
            "--project PATH project-catalog import FILE",
            "Replace the project catalogue with JSON containing artifacts, geoPolygons and terrainLayers. Retain the artefact with id default. Artefacts have id, name, optional imageIds and geoPolygonIds arrays, optional settings and string metadata. Omitted imageIds include all images. Set usesClipFilters to true to select output boundaries only through clip filters. Otherwise legacy geoPolygonIds select all polygons when omitted and none when empty. Omitted settings inherit project settings. Geographic polygons have id, name and latitude/longitude vertices. Terrain layers have id, name, elevationSource, optional imagerySource and metadata. Optional demSources have id, name, source, verticalDatum, providerId and attribution. Artefact filters have id, kind (imageSet, geographic, clip, excludeArea or dem), enabled, imageSets, polygonIds, polygonMode (cameraLocation or frustumIntersection), demSourceId, rangeMetres, clearanceMetres and optional cameraHeightOffsetMetres. excludeArea removes cameras inside polygonIds or an embedded boundary snapshot, plus optional bufferMetres, only for members of any listed imageSets (empty means all). Missing GPS is retained. A clip filter overrides legacy crops and uses polygonMode include or exclude. Enabled includes form a union, then exclusions subtract from it. Use separate IDs for includes and cutouts. Clipping does not select cameras. Image filters intersect; polygon and image-set lists within a filter are unions. DEM visibility needs GDAL and metre elevations; uncertain visibility retains images. Filters apply only to new run snapshots. Run an artefact with run start --artifact ID.")
    ];

    public int Execute(Arguments args)
    {
        var action = args.Word(1, "");
        var validAction = action == "list" && args.Words.Count == 2 || action == "import" && args.Words.Count == 3;
        if (!validAction || args.Options.Keys.Any(key => key is not ("project" or "json")))
        {
            throw new EchoException("Expected project-catalog list or import FILE. Use --help.", 2);
        }

        var store = storeFactory.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        if (action == "list")
        {
            output.Write(store.Load().Catalog);
            return 0;
        }

        var catalog = json.Read<ProjectCatalog>(args.RequiredWord(2));
        ProjectCatalogValidation.Validate(catalog);
        catalog.ActiveArtifactId = null;
        var saved = store.Edit(project =>
        {
            ProjectCatalogValidation.Validate(catalog, project.Images.Select(photo => photo.Id).ToHashSet(StringComparer.Ordinal));
            project.Catalog = catalog;
        });
        output.Write(saved.Catalog);
        return 0;
    }
}
