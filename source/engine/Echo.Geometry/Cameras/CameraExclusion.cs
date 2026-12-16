using Echo.Models;

namespace Echo.Geometry;

public static class CameraExclusion
{
    // Use a local tangent plane centred on the camera for metre-scale edge distances.
    public static bool Contains(GeoPosition gps, IReadOnlyList<GpsPolygonVertex> ring, double bufferMetres)
    {
        const double metresPerDegree = 6371008.8 * Math.PI / 180;
        var scale = metresPerDegree * Math.Cos(gps.Latitude * Math.PI / 180);
        var origin = ring[0].Longitude;
        var longitude = Math.IEEERemainder(gps.Longitude - origin, 360);
        PolygonPoint Project(GpsPolygonVertex vertex) => new(
            (Math.IEEERemainder(vertex.Longitude - origin, 360) - longitude) * scale,
            (vertex.Latitude - gps.Latitude) * metresPerDegree);

        var previous = Project(ring[^1]);
        var inside = false;
        foreach (var vertex in ring)
        {
            var next = Project(vertex);
            var dx = next.X - previous.X;
            var dy = next.Y - previous.Y;
            var lengthSquared = dx * dx + dy * dy;
            var t = lengthSquared == 0 ? 0 : Math.Clamp(-(previous.X * dx + previous.Y * dy) / lengthSquared, 0, 1);
            var x = previous.X + t * dx;
            var y = previous.Y + t * dy;
            if (x * x + y * y <= bufferMetres * bufferMetres + 1e-12)
            {
                return true;
            }

            var straddles = (previous.Y > 0) != (next.Y > 0);
            if (straddles && previous.X - dx * previous.Y / dy > 0)
            {
                inside = !inside;
            }

            previous = next;
        }

        return inside;
    }
}
