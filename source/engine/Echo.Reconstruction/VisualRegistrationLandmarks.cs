using Echo.Geometry;
using Echo.Models;

namespace Echo.Reconstruction;

internal static class VisualRegistrationLandmarks
{
    public static List<CloudPoint> Build(ReconstructionScene scene, IReadOnlyDictionary<string, Photo> photos,
        IReadOnlyList<ImagePair> pairs, CancellationToken cancellation)
    {
        var points = scene.Points.ToList();
        var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId, StringComparer.Ordinal);
        var seen = new HashSet<VisualObservationKey>();
        foreach (var point in points)
        {
            cancellation.ThrowIfCancellationRequested();
            seen.Add(Key(point.ImageA, point.PixelA));
            seen.Add(Key(point.ImageB, point.PixelB));
        }

        // Bundle output retains three-view tracks. Registration also needs verified
        // two-view landmarks at the edge of the currently reconstructed area.
        // Keep these provisional points out of the published reconstruction.
        foreach (var pair in pairs)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!cameras.TryGetValue(pair.A, out var left) || !cameras.TryGetValue(pair.B, out var right))
            {
                continue;
            }

            var tolerance = Math.Min(photos[pair.A].Width, photos[pair.B].Width) * 4.0 / 1000;
            foreach (var match in pair.Matches)
            {
                cancellation.ThrowIfCancellationRequested();
                var leftKey = Key(pair.A, match.A);
                var rightKey = Key(pair.B, match.B);
                if (seen.Contains(leftKey) || seen.Contains(rightKey))
                {
                    continue;
                }

                var triangulated = CameraGeometry.Triangulate(photos[pair.A], photos[pair.B], left, right, match, tolerance);
                if (triangulated == null)
                {
                    continue;
                }

                points.Add(new CloudPoint
                {
                    Position = triangulated.Point.Array,
                    ImageA = pair.A,
                    ImageB = pair.B,
                    PixelA = match.A,
                    PixelB = match.B,
                    Error = triangulated.Error
                });
                seen.Add(leftKey);
                seen.Add(rightKey);
            }
        }

        return points;
    }

    private static VisualObservationKey Key(string imageId, double[] pixel)
    {
        return new VisualObservationKey(imageId, (long)Math.Round(pixel[0] * 10), (long)Math.Round(pixel[1] * 10));
    }
}
