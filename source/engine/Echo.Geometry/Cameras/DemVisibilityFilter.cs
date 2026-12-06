using Echo.Models;

namespace Echo.Geometry;

public static class DemVisibilityFilter
{
    public static bool Includes(Photo photo, DemElevationGrid grid, IReadOnlyList<GeoPosition> targets,
        ProjectDemSource source, ProjectArtifactFilter filter, CancellationToken cancellation = default)
    {
        if (!ArtifactGeographicFilter.HasPose(photo))
        {
            return true;
        }

        var sameDatum = !string.Equals(source.VerticalDatum, "unknown", StringComparison.OrdinalIgnoreCase)
            && string.Equals(photo.Gps!.AltitudeDatum, source.VerticalDatum, StringComparison.OrdinalIgnoreCase);
        if (!sameDatum && !filter.CameraHeightOffsetMetres.HasValue)
        {
            return true;
        }

        var camera = new GeoPosition
        {
            Latitude = photo.Gps!.Latitude,
            Longitude = photo.Gps.Longitude,
            Altitude = photo.Gps.Altitude + (filter.CameraHeightOffsetMetres ?? 0)
        };
        var view = new CaptureFrustum(default, CameraGeometry.AttitudeRotation(photo.Attitude!),
            photo.Width / (2 * photo.FocalPixels), photo.Height / (2 * photo.FocalPixels), filter.RangeMetres, 0);
        var considered = false;
        foreach (var target in targets)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!target.Altitude.HasValue)
            {
                // Missing focal-area coverage cannot prove occlusion.
                return true;
            }

            if (!view.Contains(CameraGeometry.ToLocal(target, camera)))
            {
                continue;
            }

            considered = true;
            if (!Occluded(camera, target, grid, filter.ClearanceMetres, cancellation))
            {
                return true;
            }
        }

        // No sampled surface in view is inconclusive, rather than evidence of occlusion.
        return !considered;
    }

    public static bool Occluded(GeoPosition camera, GeoPosition target, DemElevationGrid grid,
        double clearance, CancellationToken cancellation = default)
    {
        if (!camera.Altitude.HasValue || !target.Altitude.HasValue)
        {
            return false;
        }

        var columns = Math.Abs(target.Longitude - camera.Longitude) / grid.LongitudeStep;
        var rows = Math.Abs(target.Latitude - camera.Latitude) / grid.LatitudeStep;
        var steps = Math.Max(2, (int)Math.Ceiling(Math.Max(columns, rows) * 2));
        var blocked = false;
        for (var index = 1; index < steps; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var fraction = (double)index / steps;
            var height = grid.Sample(camera.Latitude + (target.Latitude - camera.Latitude) * fraction,
                camera.Longitude + (target.Longitude - camera.Longitude) * fraction);
            if (!height.HasValue)
            {
                return false;
            }

            var rayHeight = camera.Altitude.Value + (target.Altitude.Value - camera.Altitude.Value) * fraction;
            blocked |= height.Value > rayHeight + clearance;
        }

        return blocked;
    }
}
