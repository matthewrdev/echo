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
        var demSources = catalog.DemSources ?? throw new EchoException("DEM sources must be an array.", 2);
        ValidateNames(demSources.Select(item => item?.Id), demSources.Select(item => item?.Name));
        foreach (var source in demSources)
        {
            if (string.IsNullOrWhiteSpace(source.Source) || string.IsNullOrWhiteSpace(source.VerticalDatum))
            {
                throw new EchoException("DEM sources need a raster path or ImageServer URL and a vertical datum (or unknown).", 2);
            }
        }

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
            ValidateSelection(artifact.GeoPolygonIds, polygonIds, "geographic polygon");
            ValidateSelection(artifact.ImageIds, imageIds, "image");
            ValidateFilters(artifact.Filters, polygonIds, demSources.Select(source => source.Id).ToHashSet(StringComparer.Ordinal));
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

    private static void ValidateFilters(List<ProjectArtifactFilter> filters, IReadOnlySet<string> polygons, IReadOnlySet<string> dems)
    {
        if (filters == null)
        {
            throw new EchoException("Artefact filters must be an array.", 2);
        }

        ValidateNames(filters.Select(filter => filter?.Id), filters.Select(filter => filter?.Kind));
        var included = new HashSet<string>(StringComparer.Ordinal);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var filter in filters)
        {
            if (filter.Kind is not ("geographic" or "dem" or "imageSet" or "excludeArea" or "clip"))
            {
                throw new EchoException("Unknown artefact filter kind: " + filter.Kind, 2);
            }

            var validRange = double.IsFinite(filter.RangeMetres) && filter.RangeMetres > 0 && filter.RangeMetres <= 20000;
            var validClearance = double.IsFinite(filter.ClearanceMetres) && filter.ClearanceMetres >= 0;
            var validOffset = !filter.CameraHeightOffsetMetres.HasValue || double.IsFinite(filter.CameraHeightOffsetMetres.Value);
            if (!validRange || !validClearance || !validOffset)
            {
                throw new EchoException("Filters need a range in (0, 20000] metres, nonnegative clearance and a finite height offset.", 2);
            }

            if (filter.PolygonIds == null || filter.ImageSets == null)
            {
                throw new EchoException("Filter polygons and image sets must be arrays.", 2);
            }

            ValidateSelection(filter.PolygonIds, polygons, "filter polygon");
            ValidateSelection(filter.ImageSets, null, "image set");
            ValidateExclusion(filter);
            if (filter.Kind == "clip")
            {
                if (filter.PolygonIds.Count == 0 || filter.PolygonMode is not ("include" or "exclude"))
                {
                    throw new EchoException("Clipping requires at least one polygon and an include or exclude mode.", 2);
                }

                if (filter.Enabled)
                {
                    var selection = filter.PolygonMode == "include" ? included : excluded;
                    selection.UnionWith(filter.PolygonIds);
                }

                continue;
            }

            var needsPolygons = filter.Kind is "geographic" or "dem";
            if (needsPolygons && filter.PolygonIds.Count == 0)
            {
                throw new EchoException("Geographic and DEM filters need at least one focal polygon.", 2);
            }

            if (filter.PolygonMode is not ("cameraLocation" or "frustumIntersection"))
            {
                throw new EchoException("Unknown geographic filter mode.", 2);
            }

            if (filter.Kind == "dem" && (filter.DemSourceId == null || !dems.Contains(filter.DemSourceId)))
            {
                throw new EchoException("DEM filter references an unknown DEM source.", 2);
            }

            if (filter.Kind == "imageSet" && filter.ImageSets.Count == 0)
            {
                throw new EchoException("Image-set filters need at least one set.", 2);
            }
        }

        if (included.Overlaps(excluded))
        {
            throw new EchoException("The same polygon cannot be kept and cut out in one artefact. Choose a different cutout or disable one clip.", 2);
        }
    }

    private static void ValidateExclusion(ProjectArtifactFilter filter)
    {
        if (filter.Kind != "excludeArea")
        {
            if (filter.Boundary != null || filter.BufferMetres != null)
            {
                throw new EchoException("Only area exclusions accept a boundary snapshot or buffer.", 2);
            }

            return;
        }

        var buffer = filter.BufferMetres ?? 0;
        if (!double.IsFinite(buffer) || buffer < 0)
        {
            throw new EchoException("Exclusion buffers must be finite and nonnegative.", 2);
        }

        if (filter.Boundary is not { } boundary)
        {
            if (filter.PolygonIds.Count == 0)
            {
                throw new EchoException("Choose at least one exclusion area.", 2);
            }

            return;
        }

        var namedSource = !string.IsNullOrWhiteSpace(boundary.Name) && !string.IsNullOrWhiteSpace(boundary.Source);
        if (!namedSource || string.IsNullOrWhiteSpace(boundary.Retrieved) || boundary.Rings is not { Count: > 0 })
        {
            throw new EchoException("A boundary snapshot needs a name, source, retrieval date and polygons.", 2);
        }

        GpsPolygonValidation.ValidateAll(boundary.Rings.Select((ring, index) => new GpsPolygon
        {
            Id = $"parcel-{index}",
            Vertices = ring
        }).ToArray());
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
