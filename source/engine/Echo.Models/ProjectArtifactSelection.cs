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
        var selectedIds = artifact.GeoPolygonIds
            ?? (artifact.GeoPolygonId == null ? null : new List<string> { artifact.GeoPolygonId });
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
}
