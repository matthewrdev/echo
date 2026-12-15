using Echo.Imaging;
using Echo.Infrastructure;
using Echo.Meshing;
using Echo.Models;
using Echo.Pipeline.Exporting;
using Echo.Pipeline.Features;
using Echo.Pipeline.Meshes;
using Echo.Pipeline.Runs;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Tests;

public sealed class MeshPhotographRefinerTests
{
    private readonly IProjectStoreFactory stores;
    private readonly IPhotographSharpnessSource sharpness;
    private readonly IRasterImageService images;
    private readonly IMeshBuilder meshes;
    private readonly IFileOperations files;
    private readonly IJsonCodec json;
    private readonly IPlyWriter ply;
    private readonly IImageWorkPlanner planner;
    private readonly IOrderedWorkExecutor executor;

    public MeshPhotographRefinerTests(IProjectStoreFactory stores, IPhotographSharpnessSource sharpness,
        IRasterImageService images, IMeshBuilder meshes, IFileOperations files, IJsonCodec json,
        IPlyWriter ply, IImageWorkPlanner planner, IOrderedWorkExecutor executor)
    {
        this.stores = stores;
        this.sharpness = sharpness;
        this.images = images;
        this.meshes = meshes;
        this.files = files;
        this.json = json;
        this.ply = ply;
        this.planner = planner;
        this.executor = executor;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Sharpness planning budgets full source decodes and runs unknown or oversized images alone", Planning);
        tests.Run("Parallel sharpness preserves real decoded maps, camera order and coordinator-only progress", ParallelParity);
        tests.Run("Sharpness cancellation and decoder failures join workers and preserve the original error", CancellationAndFailure);
    }

    private void Planning()
    {
        var small = Enumerable.Range(0, 12).Select(_ => new Photo { Width = 192, Height = 128 }).ToArray();
        var settings = new Settings { ProcessingMemoryBudgetMb = 256 };
        var plan = planner.Sharpness(settings, small);
        Check(plan.Workers is >= 1 and <= 4 && plan.Workers <= Math.Max(1, Environment.ProcessorCount - 2),
            "Decode concurrency must respect the CPU reserve and four-decoder cap");
        Check(plan.EstimatedBytesPerWorker * plan.Workers <= 192L * 1024 * 1024,
            "Concurrent small decodes leave headroom inside the requested processing budget");
        Check(planner.Sharpness(settings, small.Take(1).ToArray()).Workers == 1, "One image needs one worker");
        Check(planner.Sharpness(settings, [small[0], new Photo(), small[1]]).Workers == 1,
            "Missing source dimensions cannot justify parallel full-resolution decoders");

        var large = Enumerable.Range(0, 4).Select(_ => new Photo { Width = 4032, Height = 2268 }).ToArray();
        settings.ProcessingMemoryBudgetMb = 128;
        settings.FeatureWidth = 128;
        var limited = planner.Sharpness(settings, large);
        Check(limited.Workers == 1 && limited.EstimatedBytesPerWorker > 4032L * 2268 * 8,
            "The full bitmap, grayscale and decoder overhead must run alone when larger than the budget");
        settings.FeatureWidth = 8192;
        Check(planner.Sharpness(settings, large) == limited,
            "Feature analysis resolution does not change the memory needed for full-source sharpness");
        settings.ProcessingMemoryBudgetMb = 2048;
        Check(planner.Sharpness(settings, large).Workers >= limited.Workers, "More RAM cannot reduce this work plan");
        var huge = planner.Sharpness(settings, [new Photo { Width = int.MaxValue, Height = int.MaxValue }, large[0]]);
        Check(huge.Workers == 1 && huge.EstimatedBytesPerWorker > limited.EstimatedBytesPerWorker,
            "Malformed huge dimensions must saturate the estimate rather than overflow into extra workers");
    }

    private void ParallelParity()
    {
        WithPhotographs((store, photos) =>
        {
            var cameraPhotos = new[] { photos[2], photos[0], photos[5], photos[3], photos[1], photos[4] };
            var expected = Refiner(sharpness, 1).ReadSharpness(store, new Settings(), cameraPhotos, _ => { }, default);
            var saved = cameraPhotos.Skip(1).ToDictionary(photo => store.PathFor(photo.Source), photo => expected[photo.Id]);
            var reads = 0;
            var fallback = new DelegatePhotographSharpnessSource((path, token) =>
            {
                Interlocked.Increment(ref reads);
                return sharpness.Read(path, token);
            });
            var partial = Refiner(fallback, 2).ReadSharpness(store, new Settings(), cameraPhotos, _ => { }, default, saved);
            Check(reads == 1 && partial.Keys.SequenceEqual(expected.Keys), "Only missing sharpness maps should require a decode");
            Check(cameraPhotos.Skip(1).All(photo => ReferenceEquals(partial[photo.Id], expected[photo.Id])), "Reuse depth maps by exact source path");
            Check(expected.Values.Select(map => map.Sample(.5, .5)).Distinct().Count() > 1,
                "The real-image fixture must contain different sharpness evidence, not uniformly saturated maps");
            using var laterStarted = new ManualResetEventSlim();
            var active = 0;
            var concurrent = 0;
            var caller = Environment.CurrentManagedThreadId;
            var progress = new List<long>();
            var firstPath = store.PathFor(cameraPhotos[0].Source);
            var delayed = new DelegatePhotographSharpnessSource((path, cancellation) =>
            {
                var running = Interlocked.Increment(ref active);
                try
                {
                    Check(running <= 2, "Active decoders cannot exceed the resource plan");
                    if (running == 2)
                    {
                        Interlocked.Exchange(ref concurrent, 1);
                    }

                    if (path == firstPath)
                    {
                        Check(laterStarted.Wait(TimeSpan.FromSeconds(10), cancellation), "A later camera must decode concurrently with the first");
                    }
                    else
                    {
                        laterStarted.Set();
                    }

                    return sharpness.Read(path, cancellation);
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            });
            var actual = Refiner(delayed, 2).ReadSharpness(store, new Settings(), cameraPhotos, update =>
            {
                Check(Environment.CurrentManagedThreadId == caller, "Only the coordinator may publish progress");
                progress.Add(update.Completed ?? -1);
            }, default);
            Check(active == 0 && concurrent == 1, "Workers run concurrently and all join before results return");
            Check(progress.SequenceEqual(Enumerable.Range(0, cameraPhotos.Length + 1).Select(value => (long)value)),
                "Sharpness progress must be ordered and reach the camera count");
            Check(actual.Keys.SequenceEqual(cameraPhotos.Select(photo => photo.Id)), "Dictionary insertion must preserve original camera order");
            foreach (var photo in cameraPhotos)
            {
                var first = expected[photo.Id];
                var second = actual[photo.Id];
                Check(first.Width == second.Width && first.Height == second.Height, "Each map must stay attached to its own camera");
                for (var y = 0; y <= first.Height * 2; y++)
                {
                    for (var x = 0; x <= first.Width * 2; x++)
                    {
                        var u = (double)x / (first.Width * 2);
                        var v = (double)y / (first.Height * 2);
                        Check(BitConverter.DoubleToInt64Bits(first.Sample(u, v)) == BitConverter.DoubleToInt64Bits(second.Sample(u, v)),
                            "Parallel full-resolution decoding must preserve exact sharpness samples, including edges and interpolation");
                    }
                }
            }
        });
    }

    private void CancellationAndFailure()
    {
        WithPhotographs((store, photos) =>
        {
            var active = 0;
            using var cancellation = new CancellationTokenSource();
            var cancelled = new DelegatePhotographSharpnessSource((_, token) =>
            {
                Interlocked.Increment(ref active);
                try
                {
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("Cancellation was ignored");
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            });
            try
            {
                Refiner(cancelled, 2).ReadSharpness(store, new Settings(), photos, _ => { }, cancellation.Token);
                throw new InvalidOperationException("Expected cancellation");
            }
            catch (OperationCanceledException)
            {
            }

            Check(active == 0, "Cancelled decoders must all join before the caller returns");
            var expected = new EchoException("Sharpness decode failed", 5);
            var failed = new DelegatePhotographSharpnessSource((_, _) => throw expected);
            try
            {
                Refiner(failed, 2).ReadSharpness(store, new Settings(), photos, _ => { }, default);
                throw new InvalidOperationException("Expected decoder failure");
            }
            catch (EchoException error)
            {
                Check(ReferenceEquals(error, expected), "Preserve the original decoder error without an aggregate wrapper");
            }
        });
    }

    private MeshPhotographRefiner Refiner(IPhotographSharpnessSource source, int workers)
        => new(source, meshes, files, json, ply, new FixedImageWorkPlanner(workers, 0), executor);

    private void WithPhotographs(Action<IProjectStore, Photo[]> action)
    {
        var root = Path.Combine(Path.GetTempPath(), "echo-sharpness-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(root);
        store.Init();
        try
        {
            var photos = new Photo[6];
            for (var index = 0; index < photos.Length; index++)
            {
                var photo = new Photo { Id = index.ToString(), Source = $"sources/{index}.jpg", Width = 192 + index * 16, Height = 128 + index * 8 };
                using var bitmap = new SKBitmap(photo.Width, photo.Height);
                var pixels = new SKColor[photo.Width * photo.Height];
                var period = 12 + index * 8;
                for (var y = 0; y < photo.Height; y++)
                {
                    for (var x = 0; x < photo.Width; x++)
                    {
                        var value = (byte)(128 + 70 * Math.Sin(x * 2 * Math.PI / period)
                            + 40 * Math.Cos(y * 2 * Math.PI / (period + 5)));
                        pixels[y * photo.Width + x] = new SKColor(value, value, value);
                    }
                }

                bitmap.Pixels = pixels;
                images.Save(bitmap, store.PathFor(photo.Source), SKEncodedImageFormat.Jpeg);
                photos[index] = photo;
            }

            action(store, photos);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
