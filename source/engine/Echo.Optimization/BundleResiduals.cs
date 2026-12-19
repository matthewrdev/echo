using Echo.Geometry;
using Echo.Models;

namespace Echo.Optimization;

internal static class BundleResiduals
{
    private static V3? Project(Photo photo, CameraPose camera, V3 point, RadialLens lens)
    {
        var pinhole = CameraGeometry.ProjectPoint(photo, camera, point);
        if (pinhole is not { } projected || lens == default)
        {
            return pinhole;
        }

        var x = projected.X - photo.Width * .5;
        var y = projected.Y - photo.Height * .5;
        var factor = lens.Scale((x * x + y * y) / CameraGeometry.Square(camera.FocalPixels));
        return new V3(photo.Width * .5 + factor * x, photo.Height * .5 + factor * y, projected.Z);
    }

    internal static double Error(V3 point, Observation observation, Photo[] photos, List<CameraPose> cameras, RadialLens lens = default)
    {
        var p = Project(photos[observation.Camera], cameras[observation.Camera], point, lens);
        if (p == null)
        {
            return double.PositiveInfinity;
        }

        return Math.Sqrt(Math.Pow(p.Value.X - observation.Pixel[0], 2) + Math.Pow(p.Value.Y - observation.Pixel[1], 2)) * 1000 / photos[observation.Camera].Width;
    }

    internal static void EvaluateLosses(List<Track> tracks, Photo[] photos, List<CameraPose> cameras, RadialLens lens,
        int[] offsets, double[] losses, ParallelOptions options)
    {
        const int batch = 512;
        void EvaluateBatch(int partition)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            var first = partition * batch;
            var end = Math.Min(tracks.Count, first + batch);
            var index = offsets[first];
            for (var i = first; i < end; i++)
            {
                var track = tracks[i];
                foreach (var observation in track.Observations)
                {
                    var photo = photos[observation.Camera];
                    var p = Project(photo, cameras[observation.Camera], track.Point, lens);
                    if (p == null)
                    {
                        losses[index++] = 100000;
                        continue;
                    }

                    var scale = 1000.0 / photo.Width;
                    var error = Math.Sqrt(Math.Pow(p.Value.X - observation.Pixel[0], 2) + Math.Pow(p.Value.Y - observation.Pixel[1], 2)) * scale;
                    losses[index++] = error < 3 ? error * error : 6 * error - 9;
                }
            }
        }

        var batches = (tracks.Count + batch - 1) / batch;
        if (options.MaxDegreeOfParallelism == 1 || batches < 4)
        {
            for (var i = 0; i < batches; i++)
            {
                EvaluateBatch(i);
            }

            return;
        }

        Parallel.For(0, batches, options, EvaluateBatch);
    }

    internal static void MeasureErrors(List<Track> tracks, Photo[] photos, List<CameraPose> cameras, RadialLens lens,
        double[] errors, CancellationToken cancellation)
    {
        var index = 0;
        foreach (var track in tracks)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var observation in track.Observations)
            {
                errors[index++] = Error(track.Point, observation, photos, cameras, lens);
            }
        }
    }

    internal static double Median(Span<double> values)
    {
        values.Sort();
        return values.Length == 0 ? 0 : values[values.Length / 2];
    }

    internal static int TrimTracks(List<Track> tracks, double[] errors)
    {
        var read = 0;
        var write = 0;
        foreach (var track in tracks)
        {
            var start = write;
            var observations = track.Observations;
            var kept = 0;
            for (var i = 0; i < observations.Count; i++)
            {
                var error = errors[read++];
                if (error < 4)
                {
                    observations[kept++] = observations[i];
                    errors[write++] = error;
                }
            }

            observations.RemoveRange(kept, observations.Count - kept);
            if (kept < 3)
            {
                write = start;
            }
        }

        tracks.RemoveAll(track => track.Observations.Count < 3);
        return write;
    }
}
