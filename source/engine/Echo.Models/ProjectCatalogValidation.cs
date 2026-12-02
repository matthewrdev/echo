namespace Echo.Models;

public static class ProjectCatalogValidation
{
    public static void Validate(ProjectCatalog catalog, IReadOnlySet<string>? imageIds = null)
    {
        if (catalog == null)
        {
            throw new EchoException("A project needs an artefact catalogue.", 2);
        }

        var artifacts = catalog.Artifacts ?? throw new EchoException("Artefacts must be an array.", 2);
        var geoPolygons = catalog.GeoPolygons ?? throw new EchoException("Geographic polygons must be an array.", 2);
        var terrainLayers = catalog.TerrainLayers ?? throw new EchoException("Terrain layers must be an array.", 2);
        ValidateNames(artifacts.Select(item => item?.Id), artifacts.Select(item => item?.Name));
        ValidateNames(geoPolygons.Select(item => item?.Id), geoPolygons.Select(item => item?.Name));
        ValidateNames(terrainLayers.Select(item => item?.Id), terrainLayers.Select(item => item?.Name));
        if (!artifacts.Any(item => item.Id == "default"))
        {
            throw new EchoException("The default artefact must be retained.", 2);
        }

        var polygons = geoPolygons.Select(polygon => new GpsPolygon
        {
            Id = polygon.Id,
            Mode = CropRegionMode.Include,
            Vertices = polygon.Vertices
        }).ToArray();
        GpsPolygonValidation.ValidateAll(polygons);
        var polygonIds = polygons.Select(polygon => polygon.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var artifact in artifacts)
        {
            if (artifact.GeoPolygonId != null && !polygonIds.Contains(artifact.GeoPolygonId))
            {
                throw new EchoException("Artefact references an unknown geographic polygon: " + artifact.GeoPolygonId, 2);
            }

            ValidateSelection(artifact.GeoPolygonIds, polygonIds, "geographic polygon");
            ValidateSelection(artifact.ImageIds, imageIds, "image");
            artifact.Settings?.Validate();
            ValidateMetadata(artifact.Metadata);
        }

        foreach (var layer in terrainLayers)
        {
            if (string.IsNullOrWhiteSpace(layer.ElevationSource))
            {
                throw new EchoException("Terrain layers need an elevation source path or URL.", 2);
            }

            ValidateMetadata(layer.Metadata);
        }

        if (catalog.ActiveArtifactId != null && !artifacts.Any(item => item.Id == catalog.ActiveArtifactId))
        {
            throw new EchoException("Unknown active artefact.", 2);
        }
    }

    private static void ValidateSelection(List<string>? selectedIds, IReadOnlySet<string>? availableIds, string kind)
    {
        if (selectedIds == null)
        {
            return;
        }

        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in selectedIds)
        {
            var invalidId = string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl);
            var unknownId = availableIds != null && !availableIds.Contains(id);
            if (invalidId || unknownId || !unique.Add(id))
            {
                throw new EchoException("Artefact has an invalid, duplicate or unknown " + kind + " selection: " + id, 2);
            }
        }
    }

    private static void ValidateNames(IEnumerable<string?> ids, IEnumerable<string?> names)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        var invalidIds = ids.Any(id =>
        {
            var invalidId = string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl);
            return invalidId || !unique.Add(id!);
        });
        if (invalidIds)
        {
            throw new EchoException("Project entries need unique, nonempty IDs without control characters.", 2);
        }

        if (names.Any(name => string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl)))
        {
            throw new EchoException("Project entries need nonempty names without control characters.", 2);
        }
    }

    private static void ValidateMetadata(Dictionary<string, string> metadata)
    {
        if (metadata == null || metadata.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null))
        {
            throw new EchoException("Metadata must contain nonempty keys and string values.", 2);
        }
    }
}
