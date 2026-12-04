using Echo.Geometry;
using Echo.Models;

namespace Echo.Projects;

public static class PhotoCaptureCoverage
{
    public static PhotoTrimmingScale EstimateScale(IReadOnlyList<Photo> photos)
    {
        var located = photos.Where(HasPose).ToArray();
        if (located.Length < 3)
        {
            return new PhotoTrimmingScale(0, located.Length, "Insufficient camera positions; only near-identical photos can be trimmed.");
        }

        var origin = located[0].Gps!;
        var positions = located.Select(photo => CameraGeometry.ToLocal(photo.Gps!, origin)).ToArray();
        var x = Span(positions.Select(position => position.X));
        var y = Span(positions.Select(position => position.Y));
        var z = Span(positions.Select(position => position.Z));
        var span = Math.Sqrt(x * x + y * y + z * z);
        return new PhotoTrimmingScale(span, located.Length,
            "Scale uses the central 90% of camera positions. Frustum range is estimated from flight span, not measured subject distance; image agreement is also required.");
    }

    public static bool Matches(Photo left, Photo right, PhotoTrimmingScale scale, PhotoTrimmingOptions options)
    {
        var valid = HasPose(left) && HasPose(right) && scale.FlightSpanMetres > 0;
        if (!valid || left.Gps!.AltitudeDatum != right.Gps!.AltitudeDatum)
        {
            return false;
        }

        var offset = CameraGeometry.ToLocal(right.Gps!, left.Gps!);
        var horizontal = Math.Sqrt(offset.X * offset.X + offset.Z * offset.Z);
        var altitude = Math.Abs(left.Gps!.Altitude!.Value - right.Gps!.Altitude!.Value);
        var separationAllowed = horizontal <= scale.FlightSpanMetres * options.HorizontalPercent / 100
            && altitude <= scale.FlightSpanMetres * options.AltitudePercent / 100;
        if (!separationAllowed)
        {
            return false;
        }

        var leftView = View(left, default, scale.FlightSpanMetres);
        var rightView = View(right, offset, scale.FlightSpanMetres);
        var fieldOfView = Math.Min(Math.Atan(leftView.HalfWidthRatio), Math.Atan(leftView.HalfHeightRatio)) * 2;
        var angle = Math.Acos(Math.Clamp(leftView.Forward.Dot(rightView.Forward), -1, 1));
        if (angle > fieldOfView * options.DirectionPercent / 100)
        {
            return false;
        }

        var overlap = Math.Min(Coverage(leftView, rightView), Coverage(rightView, leftView));
        var gpsLikeness = Math.Clamp(1 - horizontal / (scale.FlightSpanMetres * options.HorizontalPercent / 100), 0, 1);
        var altitudeLikeness = Math.Clamp(1 - altitude / (scale.FlightSpanMetres * options.AltitudePercent / 100), 0, 1);
        var likeness = (gpsLikeness + altitudeLikeness + overlap) / 3;
        return overlap >= options.MinimumOverlapPercent / 100 && likeness >= options.MinimumCaptureLikenessPercent / 100;
    }

    private static bool HasPose(Photo photo)
    {
        var located = photo.Gps?.Altitude != null && photo.Attitude != null;
        var intrinsics = photo.Width > 0 && photo.Height > 0 && double.IsFinite(photo.FocalPixels) && photo.FocalPixels > 0;
        if (!located || !intrinsics)
        {
            return false;
        }

        return double.IsFinite(photo.Gps!.Latitude) && double.IsFinite(photo.Gps.Longitude)
            && double.IsFinite(photo.Gps.Altitude!.Value) && double.IsFinite(photo.Attitude!.Yaw)
            && double.IsFinite(photo.Attitude.Pitch) && double.IsFinite(photo.Attitude.Roll);
    }

    private static double Span(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        var trim = sorted.Length >= 20 ? (int)(sorted.Length * .05) : 0;
        return sorted[sorted.Length - 1 - trim] - sorted[trim];
    }

    private static CaptureFrustum View(Photo photo, V3 centre, double distance)
    {
        return new CaptureFrustum(centre, CameraGeometry.AttitudeRotation(photo.Attitude!),
            photo.Width / (2 * photo.FocalPixels), photo.Height / (2 * photo.FocalPixels), distance * 2, 0);
    }

    private static double Coverage(CaptureFrustum source, CaptureFrustum target)
    {
        var covered = 0;
        for (var y = 0; y < 15; y++)
        {
            for (var x = 0; x < 15; x++)
            {
                var point = source.Point((x + .5) / 7.5 - 1, (y + .5) / 7.5 - 1, source.Depth / 2);
                if (target.Contains(point))
                {
                    covered++;
                }
            }
        }

        return covered / 225.0;
    }
}
