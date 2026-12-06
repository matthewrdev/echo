using Echo.Models;

namespace Echo.Geometry;

public static class ArtifactGeographicFilter
{
    public static bool HasPose(Photo photo)
    {
        var position = photo.Gps;
        var attitude = photo.Attitude;
        var located = position?.Altitude != null && attitude != null;
        var intrinsics = photo.Width > 0 && photo.Height > 0 && double.IsFinite(photo.FocalPixels) && photo.FocalPixels > 0;
        if (!located || !intrinsics)
        {
            return false;
        }

        var finitePosition = double.IsFinite(position!.Latitude) && double.IsFinite(position.Longitude)
            && double.IsFinite(position.Altitude!.Value);
        var finiteAttitude = double.IsFinite(attitude!.Yaw) && double.IsFinite(attitude.Pitch) && double.IsFinite(attitude.Roll);
        return finitePosition && finiteAttitude;
    }

    public static CaptureFrustum Frustum(Photo photo, GeoPosition origin, double range)
    {
        return new CaptureFrustum(CameraGeometry.ToLocal(photo.Gps!, origin), CameraGeometry.AttitudeRotation(photo.Attitude!),
            photo.Width / (2 * photo.FocalPixels), photo.Height / (2 * photo.FocalPixels), range, 0);
    }

    public static bool Includes(Photo photo, IReadOnlyList<ProjectGeoPolygon> polygons, string mode, double range)
    {
        if (photo.Gps == null)
        {
            return true;
        }

        var regions = polygons.Select(polygon => new GpsPolygon
        {
            Id = polygon.Id,
            Mode = CropRegionMode.Exclude,
            Vertices = polygon.Vertices
        }).ToArray();
        var crop = new GpsCropFilter(regions, photo.Gps);
        if (mode == "cameraLocation")
        {
            return crop.IsExcluded(default);
        }

        if (!HasPose(photo))
        {
            return true;
        }

        // Project the finite frustum onto the ground plane. Polygons represent
        // vertical geographic prisms; the DEM filter refines this to the surface.
        var points = Frustum(photo, photo.Gps, range).Vertices;
        for (var first = 0; first < points.Length; first++)
        {
            for (var second = first + 1; second < points.Length; second++)
            {
                for (var third = second + 1; third < points.Length; third++)
                {
                    if (crop.ExcludesTriangle(points[first], points[second], points[third]))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
