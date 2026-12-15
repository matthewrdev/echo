using Echo.Geometry;
using Echo.Meshing;
using Echo.Models;

namespace Echo.ImageProjection;

internal static class ImageProjectionReviewBuilder
{
    public static ImageProjectionReview Build(Photo image, CameraPose pose, IReadOnlyList<ProjectedImageFeature> features,
        IMeshRaycaster mesh, CancellationToken cancellation, LensCalibration? calibration)
    {
        var camera = new CameraProjector(image, pose);
        var origin = new V3(pose.Centre);
        var result = new List<ImageProjectionReviewFeature>(features.Count);
        foreach (var feature in features)
        {
            var samples = new List<ImageProjectionReviewSample?>(feature.Samples.Count);
            foreach (var sample in feature.Samples)
            {
                cancellation.ThrowIfCancellationRequested();
                if (sample.Position == null)
                {
                    samples.Add(null);
                    continue;
                }

                var point = new V3(sample.Position);
                var projected = camera.Project(point);
                if (projected is not { } pixel)
                {
                    samples.Add(null);
                    continue;
                }

                double[] coordinates = [pixel.X, pixel.Y];
                var original = calibration?.OriginalPixel(coordinates) ?? coordinates;
                if (!InFrame(original, image))
                {
                    samples.Add(null);
                    continue;
                }

                var ray = CameraGeometry.Rotate(pose.Rotation, CameraGeometry.Ray(image, coordinates, pose));
                var hit = mesh.FirstHit(origin, ray);
                var distance = hit != null ? (double?)(hit.Value.Position - point).Length : null;
                samples.Add(new ImageProjectionReviewSample(original, distance));
            }

            result.Add(new ImageProjectionReviewFeature(feature.Id, samples));
        }

        return new ImageProjectionReview(image.Id, image.Width, image.Height, result);
    }

    private static bool InFrame(double[] pixel, Photo image) =>
        pixel[0] >= 0 && pixel[0] < image.Width && pixel[1] >= 0 && pixel[1] < image.Height;
}
