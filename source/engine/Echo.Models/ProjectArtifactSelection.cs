namespace Echo.Models;

public static class ProjectArtifactSelection
{
    public static ProjectArtifact Resolve(ProjectData project, string? artifactId)
    {
        ProjectCatalogValidation.Validate(project.Catalog, project.Images.Select(photo => photo.Id).ToHashSet(StringComparer.Ordinal));
        var id = artifactId ?? "default";
        return project.Catalog.Artifacts.SingleOrDefault(artifact => artifact.Id == id)
            ?? throw new EchoException("Unknown artefact: " + id, 2);
    }

    public static void ApplyImages(ProjectData project, ProjectArtifact artifact)
    {
        if (artifact.ImageIds == null)
        {
            return;
        }

        var selected = artifact.ImageIds.ToHashSet(StringComparer.Ordinal);
        foreach (var photo in project.Images)
        {
            photo.Enabled = photo.Enabled && selected.Contains(photo.Id);
        }
    }

    public static void ApplyPolygon(ProjectData project, ProjectArtifact artifact)
    {
        if (artifact.UsesClipFilters || artifact.Filters.Any(filter => filter.Kind == "clip"))
        {
            ApplyClipFilters(project, artifact);
            return;
        }

        // Older projects stored named includes on the artefact and exclusions in settings.
        var selectedIds = artifact.GeoPolygonIds;
        var polygons = project.Catalog.GeoPolygons
            .Where(polygon => selectedIds == null || selectedIds.Contains(polygon.Id)).ToArray();
        if (selectedIds == null && polygons.Length == 0)
        {
            return;
        }

        var cropIds = polygons.Select(polygon => polygon.Id).ToHashSet(StringComparer.Ordinal);
        var exclusions = (project.Settings.GpsPolygons ?? [])
            .Where(item => item.Mode == CropRegionMode.Exclude && !cropIds.Contains(item.Id));
        var crops = polygons.Select(polygon => new GpsPolygon
        {
            Id = polygon.Id,
            Mode = CropRegionMode.Include,
            Vertices = polygon.Vertices.ToList()
        });
        project.Settings.GpsPolygons = [.. exclusions, .. crops];
    }

    private static void ApplyClipFilters(ProjectData project, ProjectArtifact artifact)
    {
        var clips = artifact.Filters.Where(filter => filter.Enabled && filter.Kind == "clip").ToArray();
        var included = clips.Where(filter => filter.PolygonMode == "include")
            .SelectMany(filter => filter.PolygonIds).ToHashSet(StringComparer.Ordinal);
        var excluded = clips.Where(filter => filter.PolygonMode == "exclude")
            .SelectMany(filter => filter.PolygonIds).ToHashSet(StringComparer.Ordinal);
        project.Settings.GpsPolygons = project.Catalog.GeoPolygons
            .Where(polygon => included.Contains(polygon.Id) || excluded.Contains(polygon.Id))
            .Select(polygon => new GpsPolygon
            {
                Id = polygon.Id,
                Mode = excluded.Contains(polygon.Id) ? CropRegionMode.Exclude : CropRegionMode.Include,
                Vertices = polygon.Vertices.ToList()
            }).ToList();
    }
}
