using Echo.Models;
using Echo.Compute;
using Echo.Geometry;
using Echo.Telemetry;

namespace Echo.Reconstruction;

internal static class SparseTriangulator
{
    public static void Build(ReconstructionScene scene,
        Dictionary<string, Photo> images,
        List<ImagePair> pairs,
        CancellationToken cancellation, ComputeBackend backend, Action<ReconstructionScene>? checkpoint, IComputeService? compute, IPerformanceTrace? trace, Action<OperationProgress>? progress = null, Func<bool>? previewRequested = null)
    {
        var reporting = new ReconstructionProgress(progress, trace);
        reporting.Report(new OperationProgress("Triangulation", "Constructing sparse points", 0, pairs.Count, "image pairs"));
        var completed = 0;
        scene.Points.Clear();
        var cameras = new Dictionary<string, CameraPose>(scene.Cameras.Count, StringComparer.Ordinal);
        foreach (var camera in scene.Cameras)
        {
            cameras.Add(camera.ImageId, camera);
        }

        var limit = compute?.Resources?.WorkerLimit ?? Echo.Resources.ResourceSizing.Processors();
        var workers = backend == ComputeBackend.Metal ? 1 : Echo.Resources.ResourceSizing.Workers(pairs.Count, limit, minimumItems: 4);
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        var results = new List<CloudPoint>?[workers * 2];
        for (var first = 0; first < pairs.Count; first += results.Length)
        {
            var count = Math.Min(results.Length, pairs.Count - first);
            if (workers == 1)
            {
                for (var slot = 0; slot < count; slot++)
                {
                    Process(slot, pairs[first + slot]);
                }
            }
            else
            {
                Parallel.For(0, count, options, slot => Process(slot, pairs[first + slot]));
            }

            for (var slot = 0; slot < count; slot++)
            {
                cancellation.ThrowIfCancellationRequested();
                completed++;
                if (results[slot] is not { } points)
                {
                    continue;
                }

                foreach (var point in points)
                {
                    scene.Points.Add(point);
                }

                if (checkpoint != null && (previewRequested?.Invoke() ?? true))
                {
                    checkpoint(scene);
                }

                reporting.Report(new OperationProgress("Triangulation", "Constructing sparse points", completed, pairs.Count, "image pairs"));
            }
        }

        void Process(int slot, ImagePair pair)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!cameras.TryGetValue(pair.A, out var a) || !cameras.TryGetValue(pair.B, out var b))
            {
                results[slot] = null;
                return;
            }

            var points = results[slot] ??= [];
            points.Clear();
            var left = images[pair.A];
            var right = images[pair.B];
            var tolerance = 18.0 * left.Width / 1000;
            var accelerated = TriangulationCompute.TryCalculate(compute, backend, left, right, a, b, pair.Matches, tolerance, cancellation);
            for (var matchIndex = 0; matchIndex < pair.Matches.Count; matchIndex++)
            {
                if ((matchIndex & 255) == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                var match = pair.Matches[matchIndex];
                var triangulated = accelerated == null ? CameraGeometry.Triangulate(left, right, a, b, match, tolerance) : accelerated[matchIndex];
                if (triangulated != null)
                {
                    points.Add(new CloudPoint
                    {
                        Position = triangulated.Point.Array,
                        ImageA = pair.A,
                        ImageB = pair.B,
                        PixelA = match.A,
                        PixelB = match.B,
                        Error = triangulated.Error
                    });
                }
            }
        }

        reporting.Report(new OperationProgress("Triangulation", "Sparse points triangulated.", pairs.Count, pairs.Count, "image pairs"));
    }
}
