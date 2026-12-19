using Echo.Models;
using Echo.Geometry;
using Echo.Compute;

namespace Echo.Optimization;

internal sealed class BundleTrackTriangulator
{
    private readonly IComputeService? compute;
    private readonly IWorkPacing? pacing;

    public BundleTrackTriangulator(IComputeService? compute,
        IWorkPacing? pacing)
    {
        this.compute = compute;
        this.pacing = pacing;
    }

    public List<Track> Build(Photo[] photos, List<CameraPose> cameras, IReadOnlyList<ImagePair> pairs, CancellationToken cancellation, BundleTrackCache? cache)
    {
        var cameraLookup = cameras.Select((c, i) => new
        {
            c.ImageId,
            Index = i
        }).ToDictionary(c => c.ImageId, c => c.Index);
        var verified = new List<Match>?[pairs.Count];
        var limit = Echo.Resources.ResourceSizing.Workers(pairs.Count, 6);
        using (var lease = compute?.Resources?.Schedule("Verify bundle pairs", pairs.Count, 0, limit, cancellation))
        {
            var workers = lease?.Allocation.Workers ?? pacing?.LimitWorkers(limit) ?? limit;
            var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
            Parallel.For(0, pairs.Count, options, index =>
            {
                pacing?.Checkpoint(cancellation);
                var pair = pairs[index];
                if (cameraLookup.TryGetValue(pair.A, out var a) && cameraLookup.TryGetValue(pair.B, out var b))
                {
                    var threshold = Math.Max(photos[a].Width, photos[b].Width) / 1000.0;
                    verified[index] = PairGeometryVerificationCache.Inliers(pair, threshold, cancellation);
                }
            });
        }

        var topology = cache?.Find(photos, verified);
        if (topology == null)
        {
            topology = BundleTrackTopology.Connect(pairs, cameraLookup, verified, cancellation);
            cache?.Store(photos, verified, topology);
        }

        return TriangulateTracks(photos, cameras, topology, cancellation);
    }

    private List<Track> TriangulateTracks(Photo[] photos, List<CameraPose> cameras, List<Observation[]> topology, CancellationToken cancellation)
    {
        const int batch = 256;
        var limit = Echo.Resources.ResourceSizing.Workers(topology.Count, 6, minimumItems: 2048);
        using var lease = compute?.Resources?.Schedule("Triangulate bundle tracks", topology.Count, 0, limit, cancellation);
        var workers = lease?.Allocation.Workers ?? pacing?.LimitWorkers(limit) ?? limit;
        var results = new Track?[topology.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        Parallel.For(0, (topology.Count + batch - 1) / batch, options, partition =>
        {
            pacing?.Checkpoint(cancellation);
            var end = Math.Min(topology.Count, (partition + 1) * batch);
            for (var index = partition * batch; index < end; index++)
            {
                results[index] = TriangulateTrack(photos, cameras, topology[index]);
            }
        });

        var tracks = new List<Track>(results.Length);
        foreach (var track in results)
        {
            if (track != null)
            {
                tracks.Add(track);
            }
        }

        return tracks;
    }

    private Track? TriangulateTrack(Photo[] photos, List<CameraPose> cameras, Observation[] observations)
    {
        Span<double> h = stackalloc double[9];
        Span<double> rhs = stackalloc double[3];
        Span<double> inverse = stackalloc double[9];
        Span<double> position = stackalloc double[3];
        Span<double> ray = stackalloc double[3];
        h.Clear();
        rhs.Clear();
        foreach (var o in observations)
        {
            var camera = cameras[o.Camera];
            var direction = CameraGeometry.Rotate(camera.Rotation, CameraGeometry.Ray(photos[o.Camera], o.Pixel, camera)).Unit;
            ray[0] = direction.X;
            ray[1] = direction.Y;
            ray[2] = direction.Z;
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                {
                    var value = (i == j ? 1 : 0) - ray[i] * ray[j];
                    h[i * 3 + j] += value;
                    rhs[i] += value * camera.Centre[j];
                }
            }
        }

        V3 point;
        try
        {
            Matrix3Inverter.Invert(h, inverse);
            BundleMatrix.Multiply(inverse, rhs, position);
            point = new V3(position[0], position[1], position[2]);
        }
        catch (EchoException)
        {
            return null;
        }

        var finite = double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);
        if (!finite)
        {
            return null;
        }

        var valid = new List<Observation>(observations.Length);
        foreach (var observation in observations)
        {
            if (BundleResiduals.Error(point, observation, photos, cameras) < 30)
            {
                valid.Add(observation);
            }
        }

        return valid.Count < 3 ? null : new Track { Point = point, Observations = valid };
    }
}
