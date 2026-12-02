using Echo.Compute;
using Echo.DenseCloud;
using Echo.Geometry;
using Echo.Models;

namespace Echo.Tests;

public sealed class CloudResidencyTests
{
    private readonly IComputeService compute;

    public CloudResidencyTests(IComputeService compute)
    {
        this.compute = compute;
    }

    internal void Run(TestSuite tests)
    {
        using (var probe = compute.Open(ComputeBackend.Auto, default))
        {
            if (probe == null)
            {
                Console.WriteLine("SKIP cloud residency: Metal is unavailable");
                return;
            }
        }

        tests.Run("Cloud depth residency reuses uploads and preserves exact support counts", Reuse);
        tests.Run("Cloud depth residency handles eviction, budget fallback and failed sessions", Eviction);
    }

    private void Reuse()
    {
        var views = Views();
        var settings = new Settings { CloudNeighbours = 2, ComputeBackend = ComputeBackend.Metal };
        var expectedResults = views.Take(2).Select(view => CloudSupportCompute.TryCalculate(compute,
            view, [views[2], views[3]], settings, default)!).ToArray();
        var recording = new RecordingCloudComputeService(compute);
        using (var workspace = new CloudSupportWorkspace(recording, settings, views))
        {
            for (var repeat = 0; repeat < 4; repeat++)
            {
                var reference = views[repeat % 2];
                DepthView[] neighbours = [views[2], views[3]];
                var expected = expectedResults[repeat % 2];
                var actual = workspace.Calculate(reference, neighbours, default)!;
                Check(expected.AsSpan().SequenceEqual(actual.AsSpan(0, reference.Map.SampleCount)), "Resident support differs from original GPU path");
            }

            var samples = views[0].Map.SampleCount + views[1].Map.SampleCount;
            var neighbourSamples = views[2].Map.SampleCount + views[3].Map.SampleCount;
            var expectedBytes = (2L * samples + neighbourSamples) * sizeof(float);
            Check(recording.UploadedDepthBytes == expectedBytes, "Neighbours were uploaded again");
            Check(recording.Opens == 1, "Cloud did not reuse its compute session");
            Console.WriteLine($"Cloud depth uploads: {(2L * samples + 4L * neighbourSamples) * 4:N0} -> {expectedBytes:N0} bytes over four references.");
        }

        Check(recording.Disposals == recording.Opens, "Cloud leaked its compute session");
    }

    private void Eviction()
    {
        var views = Views();
        var settings = new Settings { CloudNeighbours = 3, ComputeBackend = ComputeBackend.Auto };
        var orders = new[] { new[] { 1, 2 }, new[] { 2, 3 }, new[] { 1, 3 }, new[] { 1, 2, 3 }, new[] { 2, 1 } };
        var expectedResults = orders.Select(order => CloudSupportCompute.TryCalculate(compute,
            views[0], order.Select(index => views[index]).ToArray(), settings, default)!).ToArray();
        var maximum = views.Max(view => view.Map.SampleCount);
        var recording = new RecordingCloudComputeService(compute) { Budget = maximum * 15L * 2 };
        using (var workspace = new CloudSupportWorkspace(recording, settings, views))
        {
            for (var attempt = 0; attempt < orders.Length; attempt++)
            {
                var neighbours = orders[attempt].Select(index => views[index]).ToArray();
                var expected = expectedResults[attempt];
                var actual = workspace.Calculate(views[0], neighbours, default)!;
                Check(expected.AsSpan().SequenceEqual(actual.AsSpan(0, expected.Length)), "Eviction or fallback changed support");
            }

            recording.FailNextDispatch = true;
            Check(workspace.Calculate(views[0], [views[1], views[2]], default) == null, "Auto mode did not fall back on compute failure");
            var recovered = workspace.Calculate(views[0], [views[1], views[2]], default)!;
            var original = expectedResults[0];
            Check(original.AsSpan().SequenceEqual(recovered.AsSpan(0, original.Length)), "Failed upload state leaked into the next session");
            var cancelled = false;
            try
            {
                workspace.Calculate(views[0], [views[1]], new CancellationToken(true));
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }

            Check(cancelled, "Cancellation was ignored");
        }

        Check(recording.Disposals == recording.Opens, "Eviction or failure leaked a compute session");
    }

    private DepthView[] Views()
    {
        var views = new DepthView[4];
        for (var index = 0; index < views.Length; index++)
        {
            var width = index % 2 == 0 ? 48 : 64;
            var photo = new Photo { Id = index.ToString(), Width = width, Height = 32, FocalPixels = width };
            var camera = new CameraPose { ImageId = photo.Id, Centre = [20000000 + index * .15, -30000000, 0] };
            var values = Enumerable.Range(0, width * 32).Select(sample => sample % 17 == 0 ? float.NaN : sample % 11 == 0 ? 0f : 10f).ToArray();
            var map = new DepthMap { ImageId = photo.Id, Width = width, Height = 32, Samples = new CountingDepthSamples(values) };
            views[index] = new DepthView(photo, camera, map);
        }

        return views;
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
