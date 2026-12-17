using Echo.Geometry;
using Echo.Models;

namespace Echo.Pipeline.Filtering;

internal static class TerrainVisibility
{
    // Sample each polygon separately so small or widely separated areas are represented.
    public static List<GeoPosition> Targets(ProjectGeoPolygon[] polygons, DemElevationGrid grid, CancellationToken cancellation)
    {
        var targets = new List<GeoPosition>();
        foreach (var polygon in polygons)
        {
            var vertices = polygon.Vertices;
            var west = vertices.Min(point => point.Longitude);
            var south = vertices.Min(point => point.Latitude);
            var east = vertices.Max(point => point.Longitude);
            var north = vertices.Max(point => point.Latitude);
            var origin = new GeoPosition { Longitude = west, Latitude = south, Altitude = 0 };
            var crop = new GpsCropFilter([new GpsPolygon { Mode = CropRegionMode.Include, Vertices = vertices }], origin);

            foreach (var vertex in vertices)
            {
                targets.Add(Target(grid, vertex.Latitude, vertex.Longitude));
            }

            const int resolution = 20;
            for (var row = 0; row < resolution; row++)
            {
                cancellation.ThrowIfCancellationRequested();
                var latitude = south + (row + .5) * (north - south) / resolution;
                for (var column = 0; column < resolution; column++)
                {
                    var longitude = west + (column + .5) * (east - west) / resolution;
                    var target = Target(grid, latitude, longitude);
                    if (!crop.IsExcluded(CameraGeometry.ToLocal(target, origin)))
                    {
                        targets.Add(target);
                    }
                }
            }
        }

        return targets;
    }

    private static GeoPosition Target(DemElevationGrid grid, double latitude, double longitude)
    {
        return new GeoPosition
        {
            Latitude = latitude,
            Longitude = longitude,
            Altitude = grid.Sample(latitude, longitude)
        };
    }

    public static byte[] Visible(Photo photo, DemElevationGrid grid, List<GeoPosition> targets,
        ProjectArtifactFilter filter, double margin, CancellationToken cancellation)
    {
        var camera = new GeoPosition
        {
            Latitude = photo.Gps!.Latitude,
            Longitude = photo.Gps.Longitude,
            Altitude = photo.Gps.Altitude + (filter.CameraHeightOffsetMetres ?? 0)
        };
        var view = new CaptureFrustum(default, CameraGeometry.AttitudeRotation(photo.Attitude!),
            photo.Width / (2 * photo.FocalPixels), photo.Height / (2 * photo.FocalPixels), filter.RangeMetres, margin);
        // Vertical uncertainty should not expand both sides of a level camera's horizontal field.
        var horizontal = Math.Max(photo.Gps.UncertaintyMetres, margin * Math.Abs(view.Right.Y));
        var vertical = Math.Max(photo.Gps.UncertaintyMetres, margin * Math.Abs(view.Down.Y));
        var bits = new byte[(targets.Count + 7) / 8];
        for (var index = 0; index < targets.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var target = targets[index];
            var offset = CameraGeometry.ToLocal(target, camera);
            var depth = offset.Dot(view.Forward);
            if (depth < 0 || depth > view.Depth + margin)
            {
                continue;
            }

            var outside = Math.Abs(offset.Dot(view.Right)) > depth * view.HalfWidthRatio + horizontal
                || Math.Abs(offset.Dot(view.Down)) > depth * view.HalfHeightRatio + vertical;
            if (outside || DemVisibilityFilter.Occluded(camera, target, grid, filter.ClearanceMetres + margin, cancellation))
            {
                continue;
            }

            bits[index / 8] |= (byte)(1 << (index % 8));
        }

        return bits;
    }
}
