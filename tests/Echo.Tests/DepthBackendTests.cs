using System.Buffers;
using Echo.Storage.Journals;
using System.Text.Json;
using Echo.Depth;
using Echo.Features;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.DepthEstimation;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Pipeline;
using Echo.Projects;
using Echo.Telemetry;
using SkiaSharp;

namespace Echo.Tests;

public sealed class DepthBackendTests
{
    private readonly IRasterImageService images;
    private readonly IProjectStoreFactory stores;
    private readonly IDepthEstimator composedEstimator;
    private readonly IRunContextFactory contexts;
    private readonly IFileOperations files;
    private readonly IJsonCodec json;
    private readonly IDepthExecutionPlanner planner;
    private readonly ISceneSemanticArtifacts semantics;
    private readonly ICliffRecoveryArtifacts recovery;
    private readonly IDepthCostAccelerator[] accelerators;
    private readonly IPerformanceTrace trace;

    public DepthBackendTests(IRasterImageService images, IProjectStoreFactory stores, IDepthEstimator composedEstimator,
        IRunContextFactory contexts, IFileOperations files, IJsonCodec json, IDepthExecutionPlanner planner, ISceneSemanticArtifacts semantics,
        ICliffRecoveryArtifacts recovery, IEnumerable<IDepthCostAccelerator> accelerators, IPerformanceTrace trace)
    {
        this.images = images;
        this.stores = stores;
        this.composedEstimator = composedEstimator;
        this.contexts = contexts;
        this.files = files;
        this.json = json;
        this.planner = planner;
        this.semantics = semantics;
        this.recovery = recovery;
        this.accelerators = accelerators.ToArray();
        this.trace = trace;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Metal cost validation preserves exceptional values in every SIMD lane and tail", () =>
        {
            var costs = new float[System.Numerics.Vector<float>.Count * 2 + 1];
            foreach (var valid in new[] { 0f, -0f, float.Epsilon, 2f, float.PositiveInfinity })
            {
                Array.Fill(costs, valid);
                DepthCostValidation.ValidateCosts(costs);
            }

            foreach (var invalid in new[] { float.NaN, float.NegativeInfinity, -float.Epsilon, MathF.BitIncrement(2) })
            {
                for (var index = 0; index < costs.Length; index++)
                {
                    costs[index] = invalid;
                    try
                    {
                        DepthCostValidation.ValidateCosts(costs);
                        throw new InvalidOperationException($"Accepted {invalid} at {index}");
                    }
                    catch (DepthAccelerationException)
                    {
                        // Expected rejection.
                    }

                    costs[index] = 0;
                }
            }
        });

        tests.Run("Early depth searches retain execution records and leave cached and CPU work to the ordinary pass", () =>
        {
            WithScene((store, project, scene) =>
            {
                project.Settings.DepthSuppressSky = true;
                project.Settings.SemanticMode = SemanticMode.Full;
                project.Settings.DepthBackend = "auto";
                project.Settings.ComputeBackend = ComputeBackend.Cpu;
                var run = new RunData { Id = Guid.NewGuid().ToString("N"), Target = "depth", Snapshot = project };
                using var context = contexts.Create(store, run, default, null);
                context.Start();
                context.PrepareStageResources("depth");
                using var resources = context.BeginResources("depth");
                var plan = new DepthExecutionPlan(1, 1, 1 << 20, 64L << 20);
                var execution = new ProcessingExecution { Component = "stereo" };
                var map = new SemanticMap { ImageId = scene.Cameras[0].ImageId };
                DepthMap Estimate(CameraPose camera, SemanticMap mask, List<ProcessingExecution> executions, CancellationToken token)
                {
                    token.ThrowIfCancellationRequested();
                    Check(mask == map && camera.ImageId == mask.ImageId, "Wrong mask for the camera");
                    executions.Add(execution);
                    return new DepthMap { ImageId = camera.ImageId };
                }

                var aligned = DepthSearchPlanning.AlignedPhotos(context.Images, scene);
                using var cpu = DepthSearchPlanning.TryCreate(context, scene, aligned, plan, Estimate);
                Check(cpu == null, "CPU-only work should not start during classification");
                project.Settings.ComputeBackend = ComputeBackend.Auto;
                var available = resources.AvailableBytes;
                using (var window = DepthSearchPlanning.TryCreate(context, scene, aligned, plan, Estimate))
                {
                    if (window != null)
                    {
                        window.Offer(map);
                        window.Finish();
                        var executions = new List<ProcessingExecution>();
                        Check(window.Take(map.ImageId, executions)?.ImageId == map.ImageId, "Prepared map lost");
                        Check(window.Take(map.ImageId, executions) == null, "A map must only be consumed once");
                        Check(executions.SequenceEqual([execution]), "Execution records did not follow the early result");
                    }
                }

                Check(resources.AvailableBytes == available, "Search reservation leaked");
                Directory.CreateDirectory(store.PathFor("artifacts/depth-image"));
                using var cached = DepthSearchPlanning.TryCreate(context, scene, aligned, plan, Estimate);
                Check(cached == null, "A resumed run must check depth checkpoints first");
                context.Complete();
            });
        });
        tests.Run("An oversized unplaced photo cannot shrink the depth worker budget", () =>
        {
            var project = new ProjectData
            {
                Images = [new Photo { Id = "a", Width = 2048, Height = 1152 }, new Photo { Id = "b", Width = 2048, Height = 1152 }]
            };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "a" }, new CameraPose { ImageId = "b" }] };
            var expected = planner.Plan(project, scene.Cameras.Count, 2L << 30);
            project.Images.Add(new Photo { Id = "unplaced", Width = 24000, Height = 16000 });
            var aligned = DepthSearchPlanning.AlignedPhotos(project.Images, scene);
            var actual = planner.Plan(project.Settings, aligned, 2L << 30);
            Check(actual.EstimatedBytesPerImage == expected.EstimatedBytesPerImage, "Unplaced pixels changed scratch space");
            Check(actual.ConcurrentImages == expected.ConcurrentImages, "Unplaced photos displaced depth workers");
        });
        tests.Run("Larger Metal batches use only spare memory after worker and image cache reservations", () =>
        {
            var project = new ProjectData { Images = [new Photo { Width = 2048, Height = 1152 }] };
            project.Settings.DepthConcurrency = 2;
            project.Settings.DepthWorkerThreads = 4;
            project.Settings.DepthBackend = "metal-validated";
            var original = planner.Plan(project, 10, 8L << 30);
            project.Settings.DepthBackend = "metal";
            var expanded = planner.Plan(project, 10, 8L << 30);
            Check(expanded.LargeBatches == OperatingSystem.IsMacOS(), "Unexpected platform for larger batches");
            Check(expanded.DecodedImageCacheBytes == original.DecodedImageCacheBytes, "Cache reservation changed");
            Check(expanded.ConcurrentImages == original.ConcurrentImages && expanded.WorkersPerImage == original.WorkersPerImage,
                "Larger batches displaced a worker");
            var tight = planner.Plan(project, 10, original.EstimatedBytesPerImage * original.ConcurrentImages);
            Check(!tight.LargeBatches && tight.EstimatedBytesPerImage == original.EstimatedBytesPerImage, "Exceeded the original reservation");
            project.Settings.ComputeBackend = ComputeBackend.Cpu;
            Check(!planner.Plan(project, 10, 8L << 30).LargeBatches, "CPU jobs should retain the standard plan");
        });
        tests.Run("Depth image caching scales with available memory without borrowing worker reservations", () =>
        {
            var roomy = new DepthExecutionPlan(8, 2, 1065L << 20, 42L << 30);
            Check(roomy.DecodedImageCacheBytes == 4L << 30, "Large jobs retain the tiny fixed image cache");
            var constrained = new DepthExecutionPlan(2, 1, 500L << 20, 1024L << 20);
            Check(constrained.DecodedImageCacheBytes == 24L << 20, "Cache exceeded unreserved memory");
            Check(DepthBatchSizing.Rows(128, 64, 1024, 8) == 128, "Coarse levels retained the fixed row cap");
            Check(DepthBatchSizing.Rows(128, 64, 64, 8) == 8, "One batch monopolised the coarse level");
            Check(DepthBatchSizing.Rows(128, 64, 1024, 8, 65536) == 2, "Cost buffer exceeded the device limit");
            Check(DepthBatchSizing.Rows(2038, 96) > 2, "Fine-resolution Metal batches still contain only two rows");
            Check(DepthBatchSizing.Rows(2038, 96, largeBatches: true) == 10, "Spare memory should increase work per submission");
            Check(DepthBatchSizing.Rows(128, 64, 1024, 8, 65536, true) == 2, "Expanded batches exceeded the device limit");
            Check(DepthBatchSizing.WorkerBytes(2048, 96, 9, true) >= 2 * DepthBatchSizing.WorkerBytes(2048, 96, 9),
                "Expanded scratch was not charged to the memory plan");
        });
        tests.Run("Float cost spans retain double interpolation arithmetic exactly", () =>
        {
            double[] hypotheses = [8, 10, 12];
            float[][] cases =
            [
                [.2f, .1f, .3f],
                [float.BitIncrement(.1f), .1f, float.BitIncrement(float.BitIncrement(.1f))],
                [1e-9f, 0, 2e-9f],
                [float.PositiveInfinity, .1f, .2f],
                [.1f, .1f, .1f],
                [float.MaxValue, .1f, float.MaxValue]
            ];
            foreach (var costs in cases)
            {
                var doubles = costs.Select(value => (double)value).ToArray();
                for (var plane = 0; plane < costs.Length; plane++)
                {
                    var expected = StereoDepthSearch.InterpolateDepth(hypotheses, new DepthCostValues(doubles), plane, doubles[plane]);
                    var actual = StereoDepthSearch.InterpolateDepth(hypotheses, new DepthCostValues(costs), plane, doubles[plane]);
                    Check(BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual),
                        "Direct float-span selection rounded intermediate arithmetic");
                }
            }
        });
        tests.Run("Shared sparse evidence preserves complete depth and confidence maps", () =>
            WithScene((store, project, scene) =>
            {
                for (var index = 0; index < 100; index++)
                {
                    scene.Points.Add(new CloudPoint
                    {
                        ImageA = "view0",
                        ImageB = "view-6",
                        Position = [(index % 10 - 5) * .1, (index / 10 - 5) * .1, 10],
                        Error = .5
                    });
                }

                project.Settings.DepthRangeAutomatic = true;
                project.Settings.DepthBackend = "cpu";
                var estimator = new DepthEstimator(images, []);
                var expected = estimator.Estimate(store, project, scene, scene.Cameras[0], default, 2);
                var evidence = new DepthSceneEvidence(scene, default);
                var actual = estimator.Estimate(store, project, scene, scene.Cameras[0], default, 2, sceneEvidence: evidence);
                Check(expected.Depth.AsSpan().SequenceEqual(actual.Depth) && expected.Confidence.AsSpan().SequenceEqual(actual.Confidence),
                    "Shared sparse evidence changed reconstructed geometry or confidence");
            }));
        tests.Run("Shared level leases prepare once, obey idle eviction and recover after cancelled preparation", () =>
        {
            using var images = new DepthDecodedImageCache(0);
            var cache = images.Levels;
            var key = new DepthImageLevelKey("photo", 16, true);
            var created = 0;
            GrayscaleImage Prepare()
            {
                Interlocked.Increment(ref created);
                var pixels = ArrayPool<float>.Shared.Rent(256);
                Array.Fill(pixels, .25f);
                return new GrayscaleImage(16, 16, pixels);
            }

            var levels = new GrayscaleImage[8];
            Parallel.For(0, levels.Length, index => levels[index] = cache.Rent(key, Prepare));
            Check(created == 1 && levels.All(level => ReferenceEquals(level.Pixels, levels[0].Pixels)),
                "Concurrent cache misses must prepare once");
            for (var index = 0; index < levels.Length; index++)
            {
                Check(levels[index].Pixels[0] == .25f, "Returning another lease changed an active level");
                cache.Return(key);
            }

            cache.Rent(key, Prepare);
            Check(created == 2, "A zero idle budget must evict the last returned lease");
            cache.Return(key);
            try
            {
                cache.Rent(key, () => throw new OperationCanceledException());
                throw new InvalidOperationException("Cancelled preparation was swallowed");
            }
            catch (OperationCanceledException)
            {
            }

            cache.Rent(key, Prepare);
            Check(created == 3, "A failed lazy value poisoned the cache");
            cache.Dispose();
            cache.Return(key);
        });
        tests.Run("Fine stereo levels filter the actual image resolution consistently with shared and private buffers", () =>
            WithScene((store, project, scene) =>
            {
                using var cache = new DepthDecodedImageCache(16 * 1024 * 1024);
                using var shared = new DepthSourceImages(images, store, 2, cache);
                using var privateSources = new DepthSourceImages(images, store, 2);
                var random = new Random(419);
                foreach (var sourceWidth in new[] { 640, 2048 })
                {
                    using var bitmap = new SKBitmap(sourceWidth, 32);
                    bitmap.Pixels = Enumerable.Range(0, sourceWidth * bitmap.Height)
                        .Select(_ => new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256))).ToArray();
                    var photo = new Photo { Id = "filter-" + sourceWidth, Source = "filter-" + sourceWidth + ".png", Width = sourceWidth, Height = bitmap.Height };
                    images.Save(bitmap, store.PathFor(photo.Source), SKEncodedImageFormat.Png, 100);
                    using var decoded = images.Decode(store.PathFor(photo.Source));
                    foreach (var requestedWidth in new[] { 640, 1279, 1280, 2048 })
                    {
                        var raw = images.ResizeGray(decoded, requestedWidth);
                        var expected = raw.Pixels.ToArray();
                        var scratch = new float[expected.Length];
                        var passes = sourceWidth == 2048 && requestedWidth >= 1280 ? 4 : 1;
                        for (var pass = 0; pass < passes; pass++)
                        {
                            GaussianBlur.Apply(expected, scratch, raw.Width, raw.Height, .7, default);
                            scratch.CopyTo(expected, 0);
                        }

                        var filtered = shared.ReadLevel(photo, requestedWidth, true);
                        var independent = privateSources.ReadLevel(photo, requestedWidth, true);
                        var unfiltered = shared.ReadLevel(photo, requestedWidth, false);
                        Check(filtered.Pixels.AsSpan(0, expected.Length).SequenceEqual(expected),
                            "Stereo preparation used the wrong filter strength for the actual image width");
                        Check(independent.Pixels.AsSpan(0, expected.Length).SequenceEqual(expected),
                            "Private and shared stereo preparation disagree");
                        Check(unfiltered.Pixels.AsSpan(0, expected.Length).SequenceEqual(raw.Pixels),
                            "Filtered preparation contaminated an unfiltered cache entry");
                        shared.ReleaseLevel();
                        privateSources.ReleaseLevel();
                    }
                }
            }));
        tests.Run("Parallel pyramid preparation preserves view order and shares duplicate sources", () =>
            WithScene((store, project, scene) =>
            {
                var decoded = 0;
                using var cache = new DepthDecodedImageCache(0, (_, _) => Interlocked.Increment(ref decoded));
                using var sources = new DepthSourceImages(images, store, 3, cache);
                using var serial = new DepthSourceImages(images, store, 3);
                var neighbours = new[] { 1, 0, 1 }.Select(i => new DepthNeighbour(scene.Cameras[i], project.Images[i], [])).ToArray();
                foreach (var width in new[] { 80, 160 })
                {
                    var levels = sources.ReadLevels(project.Images[0], neighbours, width, true, 4, default);
                    var expected = serial.ReadLevels(project.Images[0], neighbours, width, true, 1, default);
                    for (var index = 0; index < levels.Length; index++)
                    {
                        var size = levels[index].Width * levels[index].Height;
                        Check(levels[index].Pixels.AsSpan(0, size).SequenceEqual(expected[index].Pixels.AsSpan(0, size)),
                            "A parallel view changed position or pixel values");
                        Check(ReferenceEquals(levels[index].Pixels, levels[index % 2].Pixels), "Duplicate level was prepared twice");
                    }

                    sources.ReleaseLevel();
                    serial.ReleaseLevel();
                }

                Check(decoded == 2, "A source must be decoded only once across levels");
            }));
        tests.Run("Shared depth levels preserve filtered pixels and reuse active and idle image buffers", () =>
            WithScene((store, project, scene) =>
            {
                using var cache = new DepthDecodedImageCache(4 * 1024 * 1024);
                using var first = new DepthSourceImages(images, store, 2, cache);
                using var second = new DepthSourceImages(images, store, 2, cache);
                using var reference = new DepthSourceImages(images, store, 2);
                foreach (var filter in new[] { false, true })
                {
                    foreach (var width in new[] { 80, 160 })
                    {
                        var expected = reference.ReadLevel(project.Images[0], width, filter);
                        var actual = first.ReadLevel(project.Images[0], width, filter);
                        var shared = second.ReadLevel(project.Images[0], width, filter);
                        Check(ReferenceEquals(actual.Pixels, shared.Pixels), "Concurrent jobs must share the exact immutable level");
                        Check(actual.Pixels.AsSpan(0, actual.Width * actual.Height).SequenceEqual(expected.Pixels.AsSpan(0, expected.Width * expected.Height)),
                            "Shared preparation changed grayscale pixels");
                        first.ReleaseLevel();
                        Check(shared.Pixels.AsSpan(0, shared.Width * shared.Height).SequenceEqual(expected.Pixels.AsSpan(0, expected.Width * expected.Height)),
                            "Releasing another job corrupted an active lease");
                        second.ReleaseLevel();
                        var idle = first.ReadLevel(project.Images[0], width, filter);
                        Check(ReferenceEquals(idle.Pixels, actual.Pixels), "Reuse idle levels within the budget");
                        first.ReleaseLevel();
                        reference.ReleaseLevel();
                    }
                }

                var estimator = new DepthEstimator(images, []);
                project.Settings.DepthBackend = "cpu";
                var baseline = estimator.Estimate(store, project, scene, scene.Cameras[0], default, 2);
                var cached = estimator.Estimate(store, project, scene, scene.Cameras[0], default, 2, decodedImages: cache);
                Check(baseline.Depth.AsSpan().SequenceEqual(cached.Depth) && baseline.Confidence.AsSpan().SequenceEqual(cached.Confidence),
                    "Shared levels changed depth or confidence");
            }));
        tests.Run("Final sky search skipping preserves depth and confidence at irregular silhouettes on CPU and accelerated paths", () =>
            WithScene((store, project, scene) =>
            {
                project.Settings.DepthSuppressSky = true;
                project.Settings.DepthBackend = "cpu";
                CheckSkySkipping(new DepthEstimator(images, []), store, project, scene);
                project.Settings.DepthBackend = "metal-validated";
                CheckSkySkipping(new DepthEstimator(images, [new TestDepthCostAccelerator("incorrect")]), store, project, scene);
                CheckSkySkipping(new DepthEstimator(images, [new TestDepthCostAccelerator("failure")]), store, project, scene);
                if (Environment.GetEnvironmentVariable("ECHO_TEST_METAL") == "1")
                {
                    CheckSkySkipping(composedEstimator, store, project, scene);
                    project.Settings.DepthBackend = "metal";
                    CheckSkySkipping(composedEstimator, store, project, scene);
                }
            }));
        tests.Run("Depth batches keep independent patches and hypotheses until selection completes", () =>
        {
            using var batch = new DepthBatchScratch(3, 5, 7);
            var patch = Enumerable.Range(0, 25).Select(value => value * .125).ToArray();
            double[] refinement = [3, 4, 5, 6, 7];
            double[] planes = [2, 3, 4, 5, 6, 7, 8];
            var first = batch.Sample(19, new V3(1, 2, 3), 4, patch, refinement, planes);
            var expectedPatch = patch.ToArray();
            var expectedRefinement = refinement.ToArray();
            Array.Fill(patch, -1);
            Array.Fill(refinement, -2);
            var second = batch.Sample(20, default, 1, patch, refinement, planes);
            Check(first.Patch.Span.SequenceEqual(expectedPatch) && first.Hypotheses.Span.SequenceEqual(expectedRefinement),
                "Preparing another pixel changed retained search inputs");
            var recovered = first with
            {
                Hypotheses = planes
            };
            Check(recovered.Patch.Span.SequenceEqual(expectedPatch) && recovered.Hypotheses.Span.SequenceEqual(planes),
                "Global recovery lost the original patch");
            Check(second.Patch.Span.SequenceEqual(patch) && second.Hypotheses.Span.SequenceEqual(refinement),
                "Samples shared their patch or refinement slots");
            batch.Local.Add(first);
            batch.Global.Add(recovered);
            batch.Reset();
            var reused = batch.Sample(7, default, 2, patch, ReadOnlySpan<double>.Empty, planes);
            var empty = batch.Local.Count == 0 && batch.Global.Count == 0;
            Check(empty && reused.Hypotheses.Span.SequenceEqual(planes),
                "A reused worker batch retained an earlier pixel");
        });
        tests.Run("Replaceable depth accelerator preserves CPU output on differences, unavailability and command failure", () =>
            WithScene((store, project, scene) =>
            {
                var cpu = new DepthEstimator(images, []);
                var reference = cpu.Estimate(store, project, scene, scene.Cameras[0], default, 2);
                Check(reference.Depth.Count(value => value > 0) > 1000, "Fixture needs accepted surface samples");
                project.Settings.DepthBackend = "metal-validated";
                foreach (var mode in new[] { "incorrect", "unavailable", "failure", "invalid-count" })
                {
                    var backend = new TestDepthCostAccelerator(mode);
                    var estimator = new DepthEstimator(images, [backend]);
                    var execution = new List<ProcessingExecution>();
                    var actual = estimator.Estimate(store, project, scene, scene.Cameras[0], default, 3, execution: execution.Add);
                    Check(reference.Depth.AsSpan().SequenceEqual(actual.Depth), mode + " depth changed");
                    Check(reference.Confidence.AsSpan().SequenceEqual(actual.Confidence), mode + " confidence changed");
                    Check(execution.Count == 2, "Record every pyramid level");
                    Check(execution.All(item => item.RequestedBackend == "metal-validated" && item.FallbackReason != null), "Record requests and corrections/fallbacks");
                    Check(backend.Sessions.All(session => session.Disposed), "Release all native sessions");
                    if (mode == "incorrect")
                    {
                        Check(execution.Sum(item => item.CorrectedSearches) > 1000, "Deliberately incorrect GPU decisions must be corrected");
                        Check(execution.All(item => item.ActualBackend == "metal+cpu"), "Record actual GPU participation");
                    }
                    else
                    {
                        Check(execution.All(item => item.ActualBackend == "cpu" && item.AcceleratedSearches == 0), "Failed attempts must not be labelled Metal output");
                    }
                }

                var cancelled = new TestDepthCostAccelerator("cancel");
                try
                {
                    new DepthEstimator(images, [cancelled]).Estimate(store, project, scene, scene.Cameras[0], default, 1);
                    throw new InvalidOperationException("Cancellation must propagate");
                }
                catch (Exception error) when (error is OperationCanceledException || error is AggregateException aggregate && aggregate.InnerExceptions.All(item => item is OperationCanceledException))
                {
                }

                Check(cancelled.Sessions.All(session => session.Disposed), "Cancellation must dispose native sessions");
            }));

        tests.Run("Automatic prefers Metal without CPU duplication and explicit CPU bypasses the accelerator", () =>
            WithScene((store, project, scene) =>
            {
                Check(new Settings().DepthBackend == "auto", "New projects prefer Metal");
                Check(JsonSerializer.Deserialize<Settings>("{}", json.Options)!.DepthBackend == "auto", "Missing backend defaults to automatic");
                Check(JsonSerializer.Deserialize<Settings>("{\"depthBackend\":\"cpu\"}", json.Options)!.DepthBackend == "cpu", "Preserve explicit CPU selection");
                project.Settings.DepthBackend = "auto";
                project.Settings.Validate();
                var backend = new TestDepthCostAccelerator("reject");
                var estimator = new DepthEstimator(images, [backend]);
                var execution = new List<ProcessingExecution>();
                var map = estimator.Estimate(store, project, scene, scene.Cameras[0], default, 2, execution: execution.Add);
                Check(map.Depth.All(value => value == 0), "Fast mode must use the supplied GPU costs");
                Check(execution.All(item => item.ActualBackend == "metal" && item.AcceleratedSearches > 0), "Automatic selects available Metal");
                Check(execution.All(item => item.CpuSearches == 0 && item.ValidatedSearches == 0 && item.CorrectedSearches == 0), "Fast mode must not repeat CPU searches or claim reference validation");
                Check(backend.Sessions.All(session => session.Disposed), "Dispose fast sessions");
                project.Settings.DepthBackend = "cpu";
                var ignored = new TestDepthCostAccelerator("cancel");
                map = new DepthEstimator(images, [ignored]).Estimate(store, project, scene, scene.Cameras[0], default, 2);
                Check(ignored.Sessions.Count == 0 && map.Depth.Any(value => value > 0), "Explicit CPU never opens Metal");
            }));

        tests.Run("Fast Metal falls back on device, command and malformed cost failures and records mixed execution", () =>
            WithScene((store, project, scene) =>
            {
                var reference = new DepthEstimator(images, []).Estimate(store, project, scene, scene.Cameras[0], default, 1);
                foreach (var requested in new[] { "auto", "metal" })
                {
                    project.Settings.DepthBackend = requested;
                    project.Settings.Validate();
                    foreach (var mode in new[] { "unavailable", "failure", "invalid-count", "nan", "negative", "too-large" })
                    {
                        var backend = new TestDepthCostAccelerator(mode);
                        var execution = new List<ProcessingExecution>();
                        var actual = new DepthEstimator(images, [backend]).Estimate(store, project, scene, scene.Cameras[0], default, 1, execution: execution.Add);
                        Check(reference.Depth.AsSpan().SequenceEqual(actual.Depth) && reference.Confidence.AsSpan().SequenceEqual(actual.Confidence), mode + " fallback must preserve CPU output");
                        Check(execution.All(item => item.ActualBackend == "cpu" && item.CpuSearches > 0 && item.FallbackReason != null), mode + " must record the actual fallback");
                        Check(backend.Sessions.All(session => session.Disposed), "Release failed sessions");
                    }
                }

                // Force multiple submissions even at the coarse level. The fake
                // accelerator succeeds once and fails on the second submission.
                project.Settings.DepthPlanes = 384;
                var partial = new TestDepthCostAccelerator("partial-failure");
                var mixed = new List<ProcessingExecution>();
                new DepthEstimator(images, [partial]).Estimate(store, project, scene, scene.Cameras[0], default, 1, execution: mixed.Add);
                Check(mixed.All(item => item.ActualBackend == "metal+cpu" && item.AcceleratedSearches > 0 && item.CpuSearches > 0), "Record GPU results followed by CPU fallback");
                Check(mixed.All(item => item.ValidatedSearches == 0 && item.CorrectedSearches == 0 && item.FallbackReason != null), "Fallback is not CPU validation");
                var cancelled = new TestDepthCostAccelerator("cancel");
                try
                {
                    new DepthEstimator(images, [cancelled]).Estimate(store, project, scene, scene.Cameras[0], default, 1);
                    throw new InvalidOperationException("Fast mode must propagate cancellation");
                }
                catch (Exception error) when (error is OperationCanceledException || error is AggregateException aggregate && aggregate.InnerExceptions.All(item => item is OperationCanceledException))
                {
                }

                Check(cancelled.Sessions.All(session => session.Disposed), "Dispose cancelled fast sessions");
            }));

        if (Environment.GetEnvironmentVariable("ECHO_TEST_METAL") == "1")
        {
            tests.Run("Summary and detailed Metal tracing preserve identical depth and confidence", () =>
                WithScene((store, project, scene) =>
                {
                    project.Settings.DepthBackend = "metal";
                    DepthMap? expected = null;
                    long expectedBatches = 0;
                    foreach (var mode in new[] { PerformanceTraceMode.Detailed, PerformanceTraceMode.Summary })
                    {
                        using var session = trace.BeginRun("parity", "depth", mode);
                        var executions = new List<ProcessingExecution>();
                        var actual = composedEstimator.Estimate(store, project, scene, scene.Cameras[0], default, 2, execution: executions.Add);
                        Check(executions.All(value => value.ActualBackend == "metal" && value.AcceleratedSearches > 0),
                            "Trace parity must execute real Metal");
                        session.Finish(PerformanceStatus.Completed);
                        var saved = session.Snapshot();
                        var batches = saved.Statistics.Single(value => value.Name == "Stereo depth cost batch");
                        if (expected == null)
                        {
                            expected = actual;
                            expectedBatches = batches.Count;
                        }
                        else
                        {
                            Check(expected.Depth.AsSpan().SequenceEqual(actual.Depth) && expected.Confidence.AsSpan().SequenceEqual(actual.Confidence),
                                "Trace mode changed Metal reconstruction output");
                            Check(expectedBatches == batches.Count && batches.GpuMilliseconds > 0,
                                "Summary lost completed Metal batches or GPU timing");
                            Check(saved.Spans.All(value => value.Name != "Stereo depth cost batch"),
                                "Summary retained detailed Metal batch spans");
                        }
                    }
                }));
            tests.Run("Native depth costs preserve every bit across batch boundaries and concurrent callers", VerifyNativeBatches);
            tests.Run("Native Metal depth module executes on GPU and produces bit-identical complete pyramid maps", () =>
                WithScene((store, project, scene) =>
                {
                    project.Settings.DepthBackend = "cpu";
                    var reference = composedEstimator.Estimate(store, project, scene, scene.Cameras[0], default, 2);
                    project.Settings.DepthBackend = "metal-validated";
                    project.Settings.DepthWorkerThreads = 3;
                    var run = new RunData { Id = Guid.NewGuid().ToString("N"), Snapshot = project, Target = "depth" };
                    var context = contexts.Create(store, run, default, null);
                    context.Start();
                    var alignment = context.Build("alignment", new Dictionary<string, object?>
                    {
                        ["fixture"] = "backend"
                    }, directory => files.AtomicData(Path.Combine(directory, "scene.json"), scene));
                    context.Publish("alignment", alignment);
                    new DepthStage(files, composedEstimator, planner, semantics, recovery, new PhotographSharpnessSource(images)).Execute(context);
                    context.Complete();
                    var unit = context.DepthUnits()[0];
                    var actual = json.Read<DepthMap>(store.PathFor(unit + "/depth.json"));
                    var metadata = json.Read<ProcessingMetadata>(store.PathFor(unit + "/processing.json"));
                    // Stage metadata also contains generic compute operations
                    // such as depth filtering, which do not perform stereo searches.
                    var execution = metadata.Executions.Where(item => item.Component == "stereo-depth-search").ToList();
                    Check(execution.All(item => item.AcceleratedSearches > 0), "GPU must execute at every level; fallback-only is not a GPU integration pass");
                    Check(execution.Count == 2 && metadata.MemoryBudgetBytes > 0, "Persist all levels and resolved scheduling resources");
                    var saved = new ArtifactProcessingRecordCodec().ReadRecords(store.PathFor($"runs/{run.Id}/processing.bin"))
                        .Last(record => record.Artifact == unit).Reference;
                    Check(saved.MetadataPath == unit + "/processing.json", "Run must index the actual Metal provenance");
                    Check(reference.Depth.AsSpan().SequenceEqual(actual.Depth), "Metal depth must match CPU exactly");
                    Check(reference.Confidence.AsSpan().SequenceEqual(actual.Confidence), "Metal confidence must match CPU exactly");
                    Console.WriteLine($"Metal device: {execution[0].Device}; validated {execution.Sum(item => item.AcceleratedSearches)} searches, corrected {execution.Sum(item => item.CorrectedSearches)}");
                    project.Settings.DepthBackend = "auto";
                    var accelerated = RunDepthStage(store, project, alignment);
                    var fastUnit = accelerated.DepthUnits()[0];
                    Check(fastUnit != unit, "Fast Metal cannot reuse CPU/validated depth checkpoints");
                    var fastMetadata = json.Read<ProcessingMetadata>(store.PathFor(fastUnit + "/processing.json"));
                    Check(fastMetadata.AlgorithmVersion == "echo-depth-pyramid13-metal-overlap1-sky1-subject2", "Version the direct Metal numerical contract");
                    var fastExecution = fastMetadata.Executions.Where(item => item.Component == "stereo-depth-search").ToList();
                    Check(fastExecution.Count == 2 && fastExecution.All(item => item.ActualBackend == "metal" && item.CpuSearches == 0), "Persist actual direct GPU execution without duplicate CPU work");
                    var fastRunMetadata = new ArtifactProcessingRecordCodec().ReadRecords(store.PathFor($"runs/{accelerated.Run.Id}/processing.bin"))
                        .Last(record => record.Artifact == fastUnit).Reference;
                    Check(fastRunMetadata.MetadataPath == fastUnit + "/processing.json", "Run indexes fast Metal provenance");
                    var originalMetadata = File.ReadAllText(store.PathFor(fastUnit + "/processing.json"));
                    project.Settings.DepthBackend = "metal";
                    var reusedFast = RunDepthStage(store, project, alignment);
                    Check(reusedFast.DepthUnits()[0] == fastUnit, "Automatic and explicit Metal share compatible maps");
                    Check(File.ReadAllText(store.PathFor(fastUnit + "/processing.json")) == originalMetadata, "Reuse preserves original device and requested backend");
                    project.Settings.DepthBackend = "cpu";
                    Check(RunDepthStage(store, project, alignment).DepthUnits()[0] == unit, "CPU can still reuse the original validated map");
                }));
            tests.Run("Fast Metal preserves geometry across independent textures, low contrast and translated world origins", () =>
            {
                WithScene(CheckFastScene, 83);
                WithScene(CheckFastScene, 197, true);
                WithScene(CheckFastScene, 83, false, 1000000);
            });

        }
    }

    private RunContext RunDepthStage(IProjectStore store, ProjectData project, string alignment)
    {
        var run = new RunData { Id = Guid.NewGuid().ToString("N"), Snapshot = json.Clone(project), Target = "depth" };
        var context = contexts.Create(store, run, default, null);
        context.Start();
        context.Publish("alignment", alignment);
        new DepthStage(files, composedEstimator, planner, semantics, recovery, new PhotographSharpnessSource(images)).Execute(context);
        context.Complete();
        return context;
    }

    private void VerifyNativeBatches()
    {
        var random = new Random(517);
        var gray = Enumerable.Range(0, 32 * 32).Select(_ => (float)random.NextDouble()).ToArray();
        var views = new[] { -.1, .1 }.Select(x => new StereoView
        {
            Centre = new V3(x, 0, 0),
            Focal = 32,
            Width = 32,
            Height = 32,
            WorldToCamera = [1, 0, 0, 0, 1, 0, 0, 0, 1],
            PatchRight = new V3(1.0 / 32, 0, 0),
            PatchDown = new V3(0, 1.0 / 32, 0),
            Gray = gray
        }).ToArray();
        var samples = new DepthSearchSample[259];
        double[] hypotheses = [8, 9, 10, 11, 12];
        for (var index = 0; index < samples.Length; index++)
        {
            var x = 5 + index % 19;
            var y = 5 + index / 19;
            var patch = new double[25];
            for (var pixel = 0; pixel < patch.Length; pixel++)
            {
                patch[pixel] = gray[(y + pixel / 5 - 2) * 32 + x + pixel % 5 - 2];
            }

            var mean = patch.Average();
            for (var pixel = 0; pixel < patch.Length; pixel++)
            {
                patch[pixel] -= mean;
            }

            samples[index] = new DepthSearchSample
            {
                PixelIndex = y * 32 + x,
                Ray = new V3((x - 16.0) / 32, (y - 16.0) / 32, 1),
                Patch = patch,
                Norm = patch.Sum(value => value * value),
                Hypotheses = hypotheses
            };
        }

        using var session = accelerators.Single(accelerator => accelerator.Backend == "metal").Open(views, default);
        var expected = new float[samples.Length * hypotheses.Length];
        Check(session.Calculate(default, samples, expected, default) == expected.Length, "Incomplete reference batch");
        Check(expected.Count(float.IsFinite) > expected.Length / 2, "Batch fixture needs valid costs");
        VerifyProjectedPatchBounds(session, samples[0]);
        VerifySummaries(session, samples);
        var independent = samples.Select(sample => sample with { Hypotheses = sample.Hypotheses.ToArray() }).ToArray();
        var expanded = new float[expected.Length];
        Check(session.Calculate(default, independent, expanded, default) == expanded.Length, "Incomplete expanded batch");
        Check(expected.Select(BitConverter.SingleToInt32Bits).SequenceEqual(expanded.Select(BitConverter.SingleToInt32Bits)),
            "Compact global planes changed a GPU cost bit");
        Parallel.ForEach(new[] { 1, 7, 31, 256, 259 }, size =>
        {
            for (var start = 0; start < samples.Length; start += size)
            {
                var count = Math.Min(size, samples.Length - start);
                var batch = samples.AsSpan(start, count).ToArray();
                var costs = Enumerable.Repeat(float.NaN, size * hypotheses.Length + 13).ToArray();
                var written = session.Calculate(default, batch, costs, default);
                Check(written == count * hypotheses.Length, "Incorrect written cost count");
                for (var index = 0; index < written; index++)
                {
                    Check(BitConverter.SingleToInt32Bits(costs[index]) == BitConverter.SingleToInt32Bits(expected[start * hypotheses.Length + index]),
                        "Grouping or concurrent submission changed a GPU cost");
                }

                Check(costs.Skip(written).All(float.IsNaN), "GPU wrote beyond the logical result length");
            }
        });
        hypotheses[0] = 8.75;
        session.Calculate(default, samples, expected, default);
        independent = samples.Select(sample => sample with { Hypotheses = sample.Hypotheses.ToArray() }).ToArray();
        session.Calculate(default, independent, expanded, default);
        Check(expected.Select(BitConverter.SingleToInt32Bits).SequenceEqual(expanded.Select(BitConverter.SingleToInt32Bits)),
            "Shared plane reuse ignored updated input values");
        Parallel.ForEach(new[] { 3, 5, 7 }, count =>
        {
            var planes = Enumerable.Range(0, count).Select(index => 8.25 + index * .75).ToArray();
            var compact = samples.Select(sample => sample with { Hypotheses = planes }).ToArray();
            var separate = compact.Select(sample => sample with { Hypotheses = planes.ToArray() }).ToArray();
            var compactCosts = new float[compact.Length * count];
            var separateCosts = new float[compactCosts.Length];
            session.Calculate(default, compact, compactCosts, default);
            session.Calculate(default, separate, separateCosts, default);
            Check(compactCosts.Select(BitConverter.SingleToInt32Bits).SequenceEqual(separateCosts.Select(BitConverter.SingleToInt32Bits)),
                "Replacing shared global planes changed an in-flight batch");
        });
    }

    private void VerifySummaries(IDepthCostSession session, DepthSearchSample[] source)
    {
        foreach (var planes in new[] { 32, 65, 96 })
        {
            // Repeated depths force ties, including across the mask word boundary.
            var depths = Enumerable.Range(0, planes).Select(i => 8d + i % 11 * .75).ToArray();
            var samples = source.Select(sample => sample with { Hypotheses = depths }).ToArray();
            samples[0] = samples[0] with
            {
                Ray = new V3(0, 0, -1)
            };
            var full = new float[samples.Length * planes];
            session.Calculate(default, samples, full, default);
            var packed = Enumerable.Repeat(float.NaN, full.Length).ToArray();
            var written = session.CalculateGlobal(default, samples, packed, default, out var summarized);
            var stride = DepthCostSummary.Stride(planes);
            Check(summarized && written == samples.Length * stride, "Large shared-plane batch was not summarized");
            Check(packed.Skip(written).All(float.IsNaN), "Summary wrote beyond its logical length");
            DepthCostSummary.Validate(packed.AsSpan(0, written), planes);
            for (var i = 0; i < samples.Length; i++)
            {
                var costs = full.AsSpan(i * planes, planes);
                var summary = packed.AsSpan(i * stride, stride);
                var winner = 0;
                for (var j = 1; j < planes; j++)
                {
                    if (costs[j] < costs[winner])
                    {
                        winner = j;
                    }
                }

                Check(winner == BitConverter.SingleToInt32Bits(summary[0]), "Minimum tie order changed");
                for (var delta = -1; delta <= 1; delta++)
                {
                    var expected = (uint)(winner + delta) < planes ? costs[winner + delta] : float.PositiveInfinity;
                    Check(BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(summary[delta + 2]),
                        "Summary changed an interpolation cost");
                }

                if (costs[winner] >= .18)
                {
                    continue;
                }

                for (var plane = 0; plane < planes; plane++)
                {
                    var expected = plane != winner && (double)costs[plane] - costs[winner] < .015;
                    var word = BitConverter.SingleToUInt32Bits(summary[4 + plane / 32]);
                    Check(expected == ((word & (1u << (plane % 32))) != 0), "Competitor mask changed");
                }
            }
        }
    }

    private void VerifyProjectedPatchBounds(IDepthCostSession session, DepthSearchSample sample)
    {
        // A 32-pixel image supports bilinear samples in [0, 31). At y=29
        // the centre is visible but the final patch row is outside the image.
        int[] rows = [-1, 1, 2, 28, 29, 31];
        var samples = rows.Select(y => sample with { Ray = new V3(0, (y - 16.0) / 32, 1) }).ToArray();
        var planes = sample.Hypotheses.Length;
        var costs = new float[samples.Length * planes];
        Check(session.Calculate(default, samples, costs, default) == costs.Length, "Incomplete border batch");
        for (var i = 0; i < rows.Length; i++)
        {
            var supported = rows[i] is 2 or 28;
            foreach (var cost in costs.AsSpan(i * planes, planes))
            {
                Check(supported ? float.IsFinite(cost) : float.IsPositiveInfinity(cost),
                    $"Projected patch at row {rows[i]} has incorrect stereo support");
            }
        }
    }

    private void CheckFastScene(IProjectStore store, ProjectData project, ReconstructionScene scene)
    {
        project.Settings.DepthBackend = "cpu";
        var reference = composedEstimator.Estimate(store, project, scene, scene.Cameras[0], default, 2);
        project.Settings.DepthBackend = "auto";
        var execution = new List<ProcessingExecution>();
        var actual = composedEstimator.Estimate(store, project, scene, scene.Cameras[0], default, 3, execution: execution.Add);
        Check(execution.All(item => item.ActualBackend == "metal" && item.CpuSearches == 0), "Must exercise direct Metal at every level");
        var repeated = composedEstimator.Estimate(store, project, scene, scene.Cameras[0], default, 1);
        Check(actual.Depth.AsSpan().SequenceEqual(repeated.Depth) && actual.Confidence.AsSpan().SequenceEqual(repeated.Confidence), "Metal must be deterministic across worker counts");
        var errors = new List<double>();
        var validityChanges = 0;
        var largeDifferences = 0;
        for (var index = 0; index < actual.Depth.Length; index++)
        {
            var expected = reference.Depth[index];
            var value = actual.Depth[index];
            Check(float.IsFinite(value) && float.IsFinite(actual.Confidence[index]), "Finite maps");
            validityChanges += (expected > 0) != (value > 0) ? 1 : 0;
            if (expected > 0 && value > 0)
            {
                var error = Math.Abs((double)value - expected) / expected;
                errors.Add(error);
                largeDifferences += error > .01 ? 1 : 0;
            }
        }

        errors.Sort();
        Check(errors.Count > 1000, "Fixture must reconstruct a supported surface");
        var p99 = errors[(int)((errors.Count - 1) * .99)];
        Console.WriteLine($"Fast Metal parity: {errors.Count} common samples, {validityChanges} mask changes, p99={p99:G6}, >1%={largeDifferences}");
        Check(validityChanges <= reference.Depth.Length * .001, "At most 0.1% of pixels may change validity");
        Check(p99 <= .001, "99% of shared depths must agree within 0.1%");
        Check(largeDifferences <= errors.Count * .001, "At most 0.1% of shared depths may differ by more than 1%");
        var wrongGeometry = actual.Depth.Count(value => value > 0 && Math.Abs(value - 10) > .15);
        Check(wrongGeometry <= errors.Count * .01, "Preserve the independently known plane at depth 10");
    }

    private void CheckSkySkipping(IDepthEstimator estimator, IProjectStore store, ProjectData project, ReconstructionScene scene)
    {
        var semantics = new SemanticMap { ImageId = scene.Cameras[0].ImageId, Width = 12, Height = 8, Sky = new byte[96] };
        for (var y = 0; y < semantics.Height; y++)
        {
            for (var x = 0; x < semantics.Width; x++)
            {
                semantics.Sky[y * semantics.Width + x] = y < 3 + x / 4 ? (byte)255 : (byte)100;
            }
        }

        var baselineMetrics = new List<DepthLevelMetrics>();
        var baselineExecution = new List<ProcessingExecution>();
        var baseline = estimator.Estimate(store, project, scene, scene.Cameras[0], default, 1,
            metrics: baselineMetrics.Add, execution: baselineExecution.Add);
        DepthSkyFilter.Apply(baseline, semantics, default);
        var skippedMetrics = new List<DepthLevelMetrics>();
        var skippedExecution = new List<ProcessingExecution>();
        var actual = estimator.Estimate(store, project, scene, scene.Cameras[0], default, 3,
            metrics: skippedMetrics.Add, execution: skippedExecution.Add, skySemantics: semantics);
        DepthSkyFilter.Apply(actual, semantics, default);
        Check(baseline.Depth.Count(depth => depth > 0) > 5000, "Preserve a substantial photographed surface below the irregular skyline");
        Check(baseline.Depth.AsSpan().SequenceEqual(actual.Depth), "Skipping sky changed retained depth, including the horizon guard");
        Check(baseline.Confidence.AsSpan().SequenceEqual(actual.Confidence), "Skipping sky changed retained confidence");
        Check(skippedMetrics.Count == 2 && skippedMetrics[0].SkippedSkyPixels == 0, "Coarse estimates remain untouched");
        Check(skippedMetrics[0].GlobalSearches == baselineMetrics[0].GlobalSearches
            && skippedMetrics[0].RetainedSamples == baselineMetrics[0].RetainedSamples, "Coarse priors keep identical search and support results");
        Check(skippedMetrics[^1].SkippedSkyPixels > 5000, "Confident sky avoids thousands of final-resolution searches");
        var baselineSearches = baselineExecution[^1].CpuSearches + baselineExecution[^1].AcceleratedSearches;
        var skippedSearches = skippedExecution[^1].CpuSearches + skippedExecution[^1].AcceleratedSearches;
        Check(skippedSearches < baselineSearches * .8, "Sky skipping must reduce actual cost searches, not only reported pixels");
    }

    private void WithScene(Action<IProjectStore, ProjectData, ReconstructionScene> action, int seed = 61, bool lowContrast = false, double worldOffset = 0)
    {
        var store = stores.Open(Path.Combine(Path.GetTempPath(), "echo-backend-" + Guid.NewGuid().ToString("N")));
        store.Init();
        try
        {
            using var texture = new SKBitmap(192, 128);
            var random = new Random(seed);
            for (var y = 0; y < texture.Height; y++)
            {
                for (var x = 0; x < texture.Width; x++)
                {
                    var shade = (byte)(lowContrast ? random.Next(115, 141) : random.Next(30, 225));
                    texture.SetPixel(x, y, new SKColor(shade, shade, shade));
                }
            }

            var project = new ProjectData
            {
                Settings = new Settings { DepthSuppressSky = false, DepthWidth = 192, DepthPlanes = 49, DepthNeighbours = 2, DepthRangeAutomatic = false, DepthNear = 8, DepthFar = 12 }
            };
            var scene = new ReconstructionScene();
            foreach (var shift in new[] { 0, -6, 6 })
            {
                var id = "view" + shift;
                using var bitmap = new SKBitmap(texture.Width, texture.Height);
                for (var y = 0; y < bitmap.Height; y++)
                {
                    for (var x = 0; x < bitmap.Width; x++)
                    {
                        bitmap.SetPixel(x, y, texture.GetPixel(Math.Clamp(x + shift, 0, texture.Width - 1), y));
                    }
                }

                images.Save(bitmap, store.PathFor(id + ".png"), SKEncodedImageFormat.Png);
                project.Images.Add(new Photo { Id = id, Source = id + ".png", Width = 192, Height = 128, FocalPixels = 150 });
                scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [worldOffset + shift / 15.0, worldOffset, worldOffset] });
            }

            action(store, project, scene);
        }
        finally
        {
            Directory.Delete(store.Root, true);
        }
    }
}
