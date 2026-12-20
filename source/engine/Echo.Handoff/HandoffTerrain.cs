using System.Buffers.Binary;
using Echo.Geometry;
using Echo.Models;
using Echo.Pipeline.Exporting;
using Echo.Pipeline.Filtering;
using Echo.Projects;

namespace Echo.Handoff;

public sealed class HandoffTerrain : IHandoffTerrain
{
    private readonly IProjectStoreFactory stores;
    private readonly IHandoffTrackStore tracks;
    private readonly IDemGridReader grids;

    public HandoffTerrain(IProjectStoreFactory stores, IHandoffTrackStore tracks, IDemGridReader grids)
    {
        this.stores = stores;
        this.tracks = tracks;
        this.grids = grids;
    }

    public HandoffDem Export(string project, string projectId, string sourceId, string area, CancellationToken cancellation)
    {
        var store = stores.Open(project);
        var data = store.Load();
        if (data.Id != projectId)
        {
            throw new EchoException("The desktop project changed. Pair again.", 6);
        }

        var source = data.Catalog.DemSources.SingleOrDefault(item => item.Id == sourceId)
            ?? throw new EchoException("Sync the project to refresh its DEM sources.", 2);
        var bounds = Bounds(store, data, area);
        var grid = grids.Read(source, store.Root, bounds, cancellation);
        return new HandoffDem(data.Id, source.Id, source.Name, source.VerticalDatum, source.Attribution,
            grid.Columns, grid.Rows, grid.West, grid.North, grid.LongitudeStep, grid.LatitudeStep, Encode(grid));
    }

    private TerrainBounds Bounds(IProjectStore store, ProjectData data, string area)
    {
        var points = new List<GpsPolygonVertex>();
        if (area == "track")
        {
            var track = tracks.Read(store) ?? throw new EchoException("Sync a planned track first.", 2);
            points.AddRange(track.Segments.SelectMany(segment => segment).Select(point => new GpsPolygonVertex(point.Latitude, point.Longitude)));
        }
        else if (area.StartsWith("artifact-", StringComparison.Ordinal))
        {
            var artifact = ProjectArtifactSelection.Resolve(data, area["artifact-".Length..]);
            data.Settings = artifact.Settings ?? data.Settings;
            ProjectArtifactSelection.ApplyPolygon(data, artifact);
            points.AddRange((data.Settings.GpsPolygons ?? [])
                .Where(item => item.Mode == CropRegionMode.Include).SelectMany(item => item.Vertices));
            if (points.Count == 0)
            {
                var ids = artifact.Filters.Where(filter => filter.Enabled && filter.Kind is "geographic" or "dem")
                    .SelectMany(filter => filter.PolygonIds).ToHashSet();
                points.AddRange(data.Catalog.GeoPolygons.Where(item => ids.Contains(item.Id)).SelectMany(item => item.Vertices));
            }

            if (points.Count == 0)
            {
                ProjectArtifactSelection.ApplyImages(data, artifact);
                points.AddRange(data.Images.Where(photo => photo.Enabled && photo.Gps != null)
                    .Select(photo => new GpsPolygonVertex(photo.Gps!.Latitude, photo.Gps.Longitude)));
            }
        }
        else if (area == "photos")
        {
            points.AddRange(data.Images.Where(photo => !photo.Discarded && photo.Gps != null)
                .Select(photo => new GpsPolygonVertex(photo.Gps!.Latitude, photo.Gps.Longitude)));
        }
        else
        {
            var polygon = data.Catalog.GeoPolygons.SingleOrDefault(item => "polygon-" + item.Id == area)
                ?? throw new EchoException("Choose a project boundary.", 2);
            points.AddRange(polygon.Vertices);
        }

        if (points.Count == 0)
        {
            throw new EchoException("Choose a planned track, boundary or geotagged Mac photos.", 2);
        }

        const double margin = 0.002;
        var south = points.Min(point => point.Latitude);
        var north = points.Max(point => point.Latitude);
        var padding = margin / Math.Cos((south + north) * Math.PI / 360);
        var bounds = new TerrainBounds(points.Min(point => point.Longitude) - padding, south - margin,
            points.Max(point => point.Longitude) + padding, north + margin);
        if (!bounds.IsValid)
        {
            throw new EchoException("Choose a smaller area under half a degree across, away from the date line and poles.", 2);
        }

        return bounds;
    }

    private byte[] Encode(DemElevationGrid grid)
    {
        var bytes = new byte[checked(grid.Columns * grid.Rows * sizeof(float))];
        var offset = 0;
        var hasData = false;
        for (var row = 0; row < grid.Rows; row++)
        {
            for (var column = 0; column < grid.Columns; column++)
            {
                var elevation = grid.Elevation(column, row);
                hasData |= elevation.HasValue;
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset), (float)(elevation ?? double.NaN));
                offset += sizeof(float);
            }
        }

        if (!hasData)
        {
            throw new EchoException("This DEM has no elevation samples in the chosen area.", 2);
        }

        return bytes;
    }
}
