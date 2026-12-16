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

    public void Apply(ProjectData project, ProjectArtifact artifact, string root, CancellationToken cancellation,
        Action<string, int>? report = null)
    {
        artifact.FilterInputImageIds = artifact.Filters.Any(filter => filter.Enabled)
            ? project.Images.Where(photo => photo.Enabled).Select(photo => photo.Id).ToList() : null;
        // DEM evaluation follows cheap filters irrespective of their display order.
        foreach (var filter in artifact.Filters.Where(filter => filter.Enabled).OrderBy(filter => filter.Kind == "dem"))
        {
            cancellation.ThrowIfCancellationRequested();
            ApplyFilter(project, filter, root, cancellation);
            report?.Invoke(filter.Id, project.Images.Count(photo => photo.Enabled));
        }
    }

    private void ApplyFilter(ProjectData project, ProjectArtifactFilter filter, string root, CancellationToken cancellation)
    {
        var polygons = project.Catalog.GeoPolygons.Where(polygon => filter.PolygonIds.Contains(polygon.Id)).ToArray();
        if (filter.Kind == "dem")
        {
            ApplyDem(project, filter, polygons, root, cancellation);
            return;
        }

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

    private void ApplyDem(ProjectData project, ProjectArtifactFilter filter, ProjectGeoPolygon[] polygons,
        string root, CancellationToken cancellation)
    {
        var source = project.Catalog.DemSources.Single(source => source.Id == filter.DemSourceId);
        var photos = project.Images.Where(photo => photo.Enabled && ArtifactGeographicFilter.HasPose(photo))
            .Where(photo => ArtifactGeographicFilter.Includes(photo, polygons, "frustumIntersection", filter.RangeMetres))
            .Where(photo => filter.CameraHeightOffsetMetres.HasValue || HasMatchingDatum(photo, source)).ToArray();
        if (photos.Length == 0)
        {
            return;
        }

        var latitudes = polygons.SelectMany(polygon => polygon.Vertices.Select(vertex => vertex.Latitude))
            .Concat(photos.Select(photo => photo.Gps!.Latitude)).ToArray();
        var longitudes = polygons.SelectMany(polygon => polygon.Vertices.Select(vertex => vertex.Longitude))
            .Concat(photos.Select(photo => photo.Gps!.Longitude)).ToArray();
        var bounds = new TerrainBounds(longitudes.Min() - .00001, latitudes.Min() - .00001,
            longitudes.Max() + .00001, latitudes.Max() + .00001);
        if (!bounds.IsValid)
        {
            throw new EchoException("DEM visibility requires a local area under half a degree, within ±85° latitude. Narrow the image set or focal polygons.", 2);
        }

        var grid = grids.Read(source, root, bounds, cancellation);
        var origin = new GeoPosition { Latitude = bounds.South, Longitude = bounds.West, Altitude = 0 };
        var crop = new GpsCropFilter(polygons.Select(polygon => new GpsPolygon
        {
            Id = polygon.Id,
            Mode = CropRegionMode.Include,
            Vertices = polygon.Vertices
        }).ToArray(), origin);
        var targets = new List<GeoPosition>();
        for (var row = 0; row < grid.Rows; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var column = 0; column < grid.Columns; column++)
            {
                var target = grid.Position(column, row);
                if (!crop.IsExcluded(CameraGeometry.ToLocal(target, origin)))
                {
                    targets.Add(target);
                }
            }
        }

        // Include boundary vertices so polygons smaller than a raster cell remain represented.
        foreach (var vertex in polygons.SelectMany(polygon => polygon.Vertices))
        {
            targets.Add(new GeoPosition
            {
                Latitude = vertex.Latitude,
                Longitude = vertex.Longitude,
                Altitude = grid.Sample(vertex.Latitude, vertex.Longitude)
            });
        }

        foreach (var photo in photos)
        {
            photo.Enabled = DemVisibilityFilter.Includes(photo, grid, targets, source, filter, cancellation);
        }
    }

    private bool HasMatchingDatum(Photo photo, ProjectDemSource source)
    {
        return !string.Equals(source.VerticalDatum, "unknown", StringComparison.OrdinalIgnoreCase)
            && string.Equals(photo.Gps!.AltitudeDatum, source.VerticalDatum, StringComparison.OrdinalIgnoreCase);
    }

}
