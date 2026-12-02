using System.Diagnostics;
using Echo.Compute;
using Echo.DenseCloud;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Models;
using Echo.Projects;
using Echo.Storage.Artifacts;
using SkiaSharp;

namespace Echo.Tests;

public sealed class CloudOverlapTests
{
    private readonly IComputeService compute;
    private readonly IProjectStoreFactory stores;
    private readonly IRasterImageService images;
    private readonly ICloudExecutionPlanner planner;
    private readonly IArtifactWriteObserver writes;

    public CloudOverlapTests(IComputeService compute, IProjectStoreFactory stores, IRasterImageService images,
        ICloudExecutionPlanner planner, IArtifactWriteObserver writes)
    {
        this.compute = compute;
        this.stores = stores;
        this.images = images;
        this.planner = planner;
        this.writes = writes;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Cloud pipeline retains the serial CPU fallback output", () => Equivalence(ComputeBackend.Cpu));
        using (var probe = compute.Open(ComputeBackend.Auto, default))
        {
            if (probe == null)
            {
                Console.WriteLine("SKIP cloud overlap GPU checks: Metal is unavailable");
                return;
            }
        }

        tests.Run("Overlapped cloud processing preserves serialized bytes and caller progress", () => Equivalence(ComputeBackend.Metal));
        tests.Run("Cloud prefetch preserves current support until consumption and bounds in-flight work", Ownership);
        tests.Run("Cloud prefetch drains cancellation and reports failures at the correct image", Failures);
    }

    internal void Benchmark()
    {
        foreach (var neighbourCount in new[] { 2, 16 })
        {
            WithFixture((store, project, scene, maps) =>
            {
                project.Settings.ComputeBackend = ComputeBackend.Metal;
                project.Settings.CloudNeighbours = neighbourCount;
                project.Settings.CloudWorkerThreads = 4;
                project.Settings.CloudBatchRows = 32;
                var serial = new ReferenceCloudBuilder(images, planner, writes, compute);
                var overlapped = new CloudBuilder(images, planner, writes, compute);
                var expected = serial.Build(store, project, scene, maps, default);
                Check(expected.Samples.SequenceEqual(overlapped.Build(store, project, scene, maps, default).Samples), "Warmup outputs differ");
                var serialTimes = new List<double>();
                var overlapTimes = new List<double>();
                for (var repeat = 0; repeat < 6; repeat++)
                {
                    var overlapFirst = repeat % 2 != 0;
                    Measure(overlapFirst);
                    Measure(!overlapFirst);
                }

                void Measure(bool overlap)
                {
                    var start = Stopwatch.GetTimestamp();
                    var actual = overlap ? overlapped.Build(store, project, scene, maps, default)
                        : serial.Build(store, project, scene, maps, default);
                    var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    (overlap ? overlapTimes : serialTimes).Add(elapsed);
                    Check(expected.Samples.SequenceEqual(actual.Samples), "Timed cloud output changed");
                }

                serialTimes.Sort();
                overlapTimes.Sort();
                var serialMedian = (serialTimes[2] + serialTimes[3]) / 2;
                var overlapMedian = (overlapTimes[2] + overlapTimes[3]) / 2;
                Console.WriteLine($"Cloud overlap fixture: {maps.Sum(map => map.SampleCount):N0} depth samples; {expected.Samples.Count:N0} retained points; {neighbourCount} neighbours; 4 workers; previews off.");
                Console.WriteLine($"Serial median {serialMedian:F1} ms (range {serialTimes[0]:F1}-{serialTimes[^1]:F1}); overlap median {overlapMedian:F1} ms (range {overlapTimes[0]:F1}-{overlapTimes[^1]:F1}).");
                Console.WriteLine($"Median elapsed reduction: {(1 - overlapMedian / serialMedian) * 100:F1}%; all 12 measured outputs matched exactly.");
            }, scale: neighbourCount == 2 ? 16 : 8, imageCount: neighbourCount == 2 ? 4 : 17);
        }
    }

    private void Equivalence(ComputeBackend backend)
    {
        WithFixture((store, project, scene, maps) =>
        {
            project.Settings.ComputeBackend = backend;
            var serial = new ReferenceCloudBuilder(images, planner, writes, compute);
            var expectedProgress = new List<int>();
            var expected = serial.Build(store, project, scene, maps, default,
                update => expectedProgress.Add(update.CompletedRows));
            var expectedPath = store.PathFor("serial.cloud");
            serial.Write(expectedPath, expected);
            foreach (var streaming in new[] { true, false })
            {
                var recording = new RecordingCloudComputeService(compute) { DisableStreaming = !streaming };
                var builder = new CloudBuilder(images, planner, writes, recording);
                var progress = new List<int>();
                var thread = Environment.CurrentManagedThreadId;
                var overlapObserved = false;
                DenseCloudReport? finalPreview = null;
                var actual = builder.Build(store, project, scene, maps, default, update =>
                {
                    Check(Environment.CurrentManagedThreadId == thread, "Progress left the calling thread");
                    progress.Add(update.CompletedRows);
                    if (update.ImageId == maps[0].ImageId && recording.Submissions == 2)
                    {
                        Check(recording.Reads == 1 && recording.InFlight == 1, "Next image was read before current CPU processing completed");
                        overlapObserved = true;
                    }
                }, preview => finalPreview = preview);
                Check(expected.Samples.SequenceEqual(actual.Samples), "Point values or ordering changed");
                Check(expected.InputSamples == actual.InputSamples && expected.ImageIds.SequenceEqual(actual.ImageIds), "Cloud metadata changed");
                Check(expectedProgress.SequenceEqual(progress), "Progress row ordering changed");
                Check(finalPreview?.RetainedSamples == actual.Samples.Count, "Final preview lost cloud points");
                var actualPath = store.PathFor("overlapped.cloud");
                builder.Write(actualPath, actual);
                Check(File.ReadAllBytes(expectedPath).SequenceEqual(File.ReadAllBytes(actualPath)), "Serialized cloud bytes changed");
                if (backend == ComputeBackend.Metal && streaming)
                {
                    Check(overlapObserved, "GPU support did not overlap CPU cloud processing");
                    Check(recording.MaximumInFlight == 1, "More than one image was prefetched");
                }

                Check(recording.Opens == recording.Disposals, "A completed build retained its compute session");
            }
        });
    }

    private void Ownership()
    {
        WithFixture((store, project, scene, maps) =>
        {
            project.Settings.ComputeBackend = ComputeBackend.Metal;
            var views = MakeViews(project, scene, maps);
            var expected = CloudSupportCompute.TryCalculate(compute, views[1], [views[0], views[2]], project.Settings, default)!;
            var recording = new RecordingCloudComputeService(compute);
            using (var workspace = new CloudSupportWorkspace(recording, project.Settings, views))
            {
                var current = workspace.Calculate(views[0], [views[1], views[2]], default)!;
                var saved = (int[])current.Clone();
                workspace.Begin(views[1], [views[0], views[2]], default);
                Check(current.SequenceEqual(saved), "Prefetch overwrote CPU-owned support counts");
                Expect<InvalidOperationException>(() => workspace.Begin(views[2], [views[0], views[1]], default));
                var next = workspace.Complete(default)!;
                Check(ReferenceEquals(current, next), "Prefetch allocated another full-size managed support buffer");
                Check(expected.AsSpan().SequenceEqual(next.AsSpan(0, expected.Length)), "Prefetched support counts differ");
                Expect<InvalidOperationException>(() => workspace.Complete(default));
                Check(recording.MaximumInFlight == 1, "Submission count was unbounded");
                workspace.Begin(views[2], [views[0], views[1]], default);
            }

            Check(recording.Opens == recording.Disposals && recording.InFlight == 0, "Disposal failed to drain a prefetched image");
        });
    }

    private void Failures()
    {
        WithFixture((store, project, scene, maps) =>
        {
            project.Settings.ComputeBackend = ComputeBackend.Metal;
            var recording = new RecordingCloudComputeService(compute) { FailOnSubmission = 2 };
            var builder = new CloudBuilder(images, planner, writes, recording);
            var lastRows = 0;
            Expect<ComputeException>(() => builder.Build(store, project, scene, maps, default, update => lastRows = update.CompletedRows));
            Check(lastRows == maps[0].Height, "A future image failure interrupted the current CPU image");
            Check(recording.Opens == recording.Disposals, "Submission failure leaked a session");

            recording = new RecordingCloudComputeService(compute);
            builder = new CloudBuilder(images, planner, writes, recording);
            using var cancellation = new CancellationTokenSource();
            var callbacks = 0;
            Expect<OperationCanceledException>(() => builder.Build(store, project, scene, maps, cancellation.Token, _ =>
            {
                callbacks++;
                Check(recording.InFlight == 1, "Cancellation fixture had no pending GPU image");
                cancellation.Cancel();
            }));
            Check(callbacks == 1 && recording.Opens == recording.Disposals, "Cancellation did not drain pending work promptly");

            project.Settings.ComputeBackend = ComputeBackend.Auto;
            var serialFailure = new RecordingCloudComputeService(compute) { FailOnSubmission = 2 };
            var expectedFallback = new ReferenceCloudBuilder(images, planner, writes, serialFailure)
                .Build(store, project, scene, maps, default);
            var overlapFailure = new RecordingCloudComputeService(compute) { FailOnSubmission = 2 };
            var actualFallback = new CloudBuilder(images, planner, writes, overlapFailure)
                .Build(store, project, scene, maps, default);
            Check(expectedFallback.Samples.SequenceEqual(actualFallback.Samples), "Prefetched automatic fallback changed the cloud");
            Check(overlapFailure.Opens == overlapFailure.Disposals, "Automatic fallback leaked its session");

            var views = MakeViews(project, scene, maps);
            var expected = CloudSupportCompute.TryCalculate(compute, views[0], [views[1], views[2]], project.Settings, default)!;
            recording = new RecordingCloudComputeService(compute);
            using (var workspace = new CloudSupportWorkspace(recording, project.Settings, views))
            {
                workspace.Begin(views[0], [views[1], views[2]], default);
                recording.FailNextRead = true;
                Check(workspace.Complete(default) == null, "Read failure did not retain CPU fallback");
                var recovered = workspace.Calculate(views[0], [views[1], views[2]], default)!;
                Check(expected.AsSpan().SequenceEqual(recovered.AsSpan(0, expected.Length)), "Failed work leaked into the next result");
            }

            Check(recording.Opens == recording.Disposals, "Read failure leaked a session");
        });
    }

    private DepthView[] MakeViews(ProjectData project, ReconstructionScene scene, IReadOnlyList<DepthMap> maps)
    {
        return maps.Select((map, index) => new DepthView(project.Images[index], scene.Cameras[index], map)).ToArray();
    }

    private void WithFixture(Action<IProjectStore, ProjectData, ReconstructionScene, IReadOnlyList<DepthMap>> action, int scale = 1, int imageCount = 4)
    {
        var root = Path.Combine(Path.GetTempPath(), "echo-cloud-overlap-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(root);
        store.Init();
        try
        {
            var project = new ProjectData { Settings = new Settings { CloudNeighbours = 2, CloudWorkerThreads = 2, CloudBatchRows = 7 } };
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            for (var index = 0; index < imageCount; index++)
            {
                var width = (index % 2 == 0 ? 64 : 80) * scale;
                var height = 48 * scale;
                var id = "image" + index;
                using var bitmap = new SKBitmap(width, height);
                bitmap.Erase(new SKColor((byte)(index * 60), 80, 140));
                images.Save(bitmap, store.PathFor(id + ".png"), SKEncodedImageFormat.Png);
                project.Images.Add(new Photo { Id = id, Source = id + ".png", Width = width, Height = height, FocalPixels = width });
                scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [20000000 + index * .25, -30000000, 0] });
                var depth = Enumerable.Range(0, width * height).Select(sample => sample % 7 == index ? 0f : sample % 17 == index ? float.NaN : 10f).ToArray();
                maps.Add(new DepthMap { ImageId = id, Width = width, Height = height, Samples = new CountingDepthSamples(depth) });
            }

            action(store, project, scene, maps);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private void Expect<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
