using Echo.Geometry;
using Echo.Models;
using Echo.Pipeline.Exporting;

namespace Echo.Pipeline.Filtering;

public sealed class ArtifactInputFilter : IArtifactInputFilter
{
    private readonly IDemGridReader grids;

    public ArtifactInputFilter(IDemGridReader grids)
    {
        this.grids = grids;
    }

    public List<TerrainFootprint> Apply(ProjectData project, ProjectArtifact artifact, string root, CancellationToken cancellation,
        Action<string, int>? report = null)
    {
        var inputs = artifact.Filters.Where(filter => filter.Enabled && filter.Kind != "clip").ToArray();
        artifact.FilterInputImageIds = inputs.Length > 0
            ? project.Images.Where(photo => photo.Enabled).Select(photo => photo.Id).ToList() : null;
        var footprints = new List<TerrainFootprint>();
        var automatic = LocalSource(project, artifact, root);
        // DEM evaluation follows cheap filters irrespective of their display order.
        foreach (var filter in inputs.OrderBy(filter => filter.Kind == "dem"))
        {
            cancellation.ThrowIfCancellationRequested();
            var polygons = project.Catalog.GeoPolygons.Where(polygon => filter.PolygonIds.Contains(polygon.Id)).ToArray();
            if (filter.Kind != "dem")
            {
                ApplyFilter(project, filter, polygons, cancellation);
            }

            var focal = filter.Kind == "geographic" && filter.PolygonMode == "frustumIntersection";
            if (filter.Kind == "dem" || (focal && automatic != null))
            {
                var source = filter.Kind == "dem"
                    ? project.Catalog.DemSources.Single(item => item.Id == filter.DemSourceId) : automatic!;
                var footprint = ApplyDem(project, filter, polygons, source, root, cancellation);
                if (footprint.Visible.Count > 0)
                {
                    footprints.Add(footprint);
                }
            }

            report?.Invoke(filter.Id, project.Images.Count(photo => photo.Enabled));
        }

        return footprints;
    }

    private ProjectDemSource? LocalSource(ProjectData project, ProjectArtifact artifact, string root)
    {
        // Never guess between surveys or initiate a download for an ordinary geographic filter.
        if (project.Catalog.DemSources.Count != 1 || artifact.Filters.Any(item => item.Enabled && item.Kind == "dem"))
        {
            return null;
        }

        var source = project.Catalog.DemSources[0];
        return File.Exists(Path.Combine(root, source.Source)) ? source : null;
    }

    private void ApplyFilter(ProjectData project, ProjectArtifactFilter filter, ProjectGeoPolygon[] polygons, CancellationToken cancellation)
    {
        if (filter.Kind == "excludeArea")
        {
            ApplyExclusion(project, filter, polygons, cancellation);
            return;
        }

        foreach (var photo in project.Images.Where(photo => photo.Enabled))
        {
            cancellation.ThrowIfCancellationRequested();
            photo.Enabled = filter.Kind == "imageSet"
                ? photo.Sets.Any(filter.ImageSets.Contains)
                : ArtifactGeographicFilter.Includes(photo, polygons, filter.PolygonMode, filter.RangeMetres);
        }
    }

    private void ApplyExclusion(ProjectData project, ProjectArtifactFilter filter,
        ProjectGeoPolygon[] polygons, CancellationToken cancellation)
    {
        var rings = polygons.Select(polygon => polygon.Vertices).Concat(filter.Boundary?.Rings ?? []).ToArray();
        foreach (var photo in project.Images.Where(photo => photo.Enabled))
        {
            cancellation.ThrowIfCancellationRequested();
            var inScope = filter.ImageSets.Count == 0 || photo.Sets.Any(filter.ImageSets.Contains);
            if (inScope && photo.Gps is { } gps)
            {
                photo.Enabled = !rings.Any(ring => CameraExclusion.Contains(gps, ring, filter.BufferMetres ?? 0));
            }
        }
    }

    private TerrainFootprint ApplyDem(ProjectData project, ProjectArtifactFilter filter, ProjectGeoPolygon[] polygons,
        ProjectDemSource source, string root, CancellationToken cancellation)
    {
        var result = new TerrainFootprint();
        var automatic = filter.Kind == "geographic";
        var protectedPhotos = project.Hints.Where(hint => hint.Enabled && hint.Type is "camera" or "tie" or "overlap")
            .SelectMany(hint => new[] { hint.ImageId, hint.OtherImageId }).ToHashSet();
        var photos = project.Images.Where(photo => photo.Enabled && ArtifactGeographicFilter.HasPose(photo))
            .Where(photo => !protectedPhotos.Contains(photo.Id))
            .Where(photo => automatic || ArtifactGeographicFilter.Includes(photo, polygons, "frustumIntersection", filter.RangeMetres))
            .ToArray();
        if (photos.Length == 0 || polygons.Length == 0)
        {
            return result;
        }

        var latitudes = polygons.SelectMany(polygon => polygon.Vertices.Select(vertex => vertex.Latitude))
            .Concat(photos.Select(photo => photo.Gps!.Latitude)).ToArray();
        var longitudes = polygons.SelectMany(polygon => polygon.Vertices.Select(vertex => vertex.Longitude))
            .Concat(photos.Select(photo => photo.Gps!.Longitude)).ToArray();
        var bounds = new TerrainBounds(longitudes.Min() - .00001, latitudes.Min() - .00001,
            longitudes.Max() + .00001, latitudes.Max() + .00001);
        if (!bounds.IsValid)
        {
            if (automatic)
            {
                return result;
            }

            throw new EchoException("DEM visibility requires a local area under half a degree, within ±85° latitude. Narrow the image set or focal polygons.", 2);
        }

        DemElevationGrid grid;
        try
        {
            grid = grids.Read(source, root, bounds, cancellation);
        }
        catch (EchoException) when (automatic)
        {
            // The optional local raster may be unavailable on another workstation.
            return result;
        }

        var targets = TerrainVisibility.Targets(polygons, grid, cancellation);
        if (targets.Count == 0 || targets.Any(target => !target.Altitude.HasValue))
        {
            return result;
        }

        var inferHeights = automatic && CanEstimateHeights(photos, grid, source);
        foreach (var photo in photos)
        {
            var calibrated = filter.CameraHeightOffsetMetres.HasValue || HasMatchingDatum(photo, source);
            var margin = photo.Gps!.UncertaintyMetres;
            if (!calibrated)
            {
                var ground = grid.Sample(photo.Gps.Latitude, photo.Gps.Longitude);
                var uncertain = !inferHeights || !string.Equals(photo.Gps.AltitudeDatum, "unknown", StringComparison.OrdinalIgnoreCase);
                margin = Math.Max(20, margin * 2);
                if (uncertain || !ground.HasValue || photo.Gps.Altitude < ground - margin)
                {
                    continue;
                }
            }

            var visible = TerrainVisibility.Visible(photo, grid, targets, filter, margin, cancellation);
            photo.Enabled = visible.Any(value => value != 0);
            if (photo.Enabled)
            {
                result.Visible.Add(photo.Id, visible);
            }
        }

        return result;
    }

    private bool CanEstimateHeights(Photo[] photos, DemElevationGrid grid, ProjectDemSource source)
    {
        if (!string.Equals(source.VerticalDatum, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Use unlabelled elevations only when a substantial ground-level sample agrees with the raster.
        var unknown = photos.Select(photo => photo.Gps!)
            .Where(gps => string.Equals(gps.AltitudeDatum, "unknown", StringComparison.OrdinalIgnoreCase)).ToArray();
        var nearGround = unknown.Count(gps => grid.Sample(gps.Latitude, gps.Longitude) is double height
            && Math.Abs(height - gps.Altitude!.Value) <= 10);
        return nearGround >= 5 && nearGround >= unknown.Length / 5.0;
    }

    private bool HasMatchingDatum(Photo photo, ProjectDemSource source)
    {
        return !string.Equals(source.VerticalDatum, "unknown", StringComparison.OrdinalIgnoreCase)
            && string.Equals(photo.Gps!.AltitudeDatum, source.VerticalDatum, StringComparison.OrdinalIgnoreCase);
    }

}
