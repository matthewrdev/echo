using Echo.Models;
using Echo.DenseCloud;
using Echo.Imaging;
using Echo.Geometry;
using Echo.Projects;
using Echo.Storage.Artifacts;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using SkiaSharp;

namespace Echo.Tests;

public sealed class CloudProcessingTests
{
    private readonly ICloudBuilder builder;
    private readonly ICloudExecutionPlanner planner;
    private readonly IProjectStoreFactory stores;
    private readonly IRasterImageService images;

    public CloudProcessingTests(ICloudBuilder builder, ICloudExecutionPlanner planner, IProjectStoreFactory stores, IRasterImageService images)
    {
        this.builder = builder;
        this.planner = planner;
        this.stores = stores;
        this.images = images;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Dense cloud and previews remain complete when include or exclude regions change", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-crop-cloud-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(root);
            store.Init();
            try
            {
                var project = new ProjectData();
                var scene = new ReconstructionScene();
                var maps = MakePlane(store, project, scene);
                var original = builder.Build(store, project, scene, maps, default);
                foreach (var shape in Enum.GetValues<ExclusionShape>())
                {
                    foreach (var mode in Enum.GetValues<CropRegionMode>())
                    {
                        var region = new ExclusionRegion { Shape = shape, Mode = mode, RotationY = 30, CentreZ = 10, Width = 3, Height = 3, Depth = 3, Radius = 1.5 };
                        project.Settings.ExclusionRegions = [region];
                        var cloud = builder.Build(store, project, scene, maps, default);
                        Check(cloud.Samples.SequenceEqual(original.Samples), "Cropping must not change cloud samples or validation support");
                        Check(builder.Report(cloud).RetainedSamples == original.Samples.Count,
                            "Cloud previews must describe the complete reusable cloud");
                    }
                }

                project.Settings.ExclusionRegions.Clear();
                Check(builder.Build(store, project, scene, maps, default).Samples.SequenceEqual(original.Samples),
                    "Removing exclusions must restore the original cloud from saved depths");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });
        tests.Run("Depth projection rejects points outside the image before integer conversion", () =>
        {
            var photo = new Photo { Width = 64, Height = 48, FocalPixels = 64 };
            var depths = new float[64 * 48];
            Array.Fill(depths, 10);
            var map = new DepthMap { Width = 64, Height = 48, Depth = depths };
            var view = new DepthView(photo, new CameraPose(), map);
            foreach (var point in new[]
            {
                new V3(1, 0, 1e-300), new V3(0, 1, 1e-300),
                new V3(-1, 0, 1e-300), new V3(0, -1, 1e-300),
                new V3(double.NaN, 0, 1), new V3(double.PositiveInfinity, 0, 1),
                new V3(0, 0, -1), new V3(0, 0, 0)
            })
            {
                Check(double.IsNaN(view.Difference(point)), "Unprojectable points have no supporting depth");
            }

            Check(view.Difference(new V3(0, 0, 10)) == 0, "Valid projections keep their depth difference");
        });
        tests.Run("Cloud support rejects depth-edge interpolation and inconsistent return projections", () =>
        {
            var photo = new Photo { Width = 64, Height = 48, FocalPixels = 64 };
            var depths = new float[64 * 48];
            Array.Fill(depths, 10);
            var map = new DepthMap { Width = 64, Height = 48, Depth = depths };
            var reference = new DepthView(photo, new CameraPose(), map);
            var point = new V3(0, 0, 10);
            Check(reference.TrySurfacePoint(point, .01, out var surface), "A continuous plane supplies support");
            Check(reference.ReprojectsTo(surface, 32, 24, .01), "Consistent support returns to the source pixel");
            depths[24 * 64 + 32] = 5;
            depths[24 * 64 + 33] = 15;
            var edge = new V3(10.0 / 128, 0, 10);
            Check(Math.Abs(reference.Difference(edge)) < 1e-8, "Legacy interpolation invents a depth between surfaces");
            Check(!reference.TrySurfacePoint(edge, .01, out _), "The invented surface is not accepted as support");
            Array.Fill(depths, 10.08f);
            var neighbour = new DepthView(photo, new CameraPose { Centre = [2, 0, 0] }, map);
            Check(neighbour.TrySurfacePoint(point, .01, out surface), "Depth tolerance alone accepts this sample");
            Check(!reference.ReprojectsTo(surface, 32, 24, .01), "Round-trip consistency rejects its pixel mismatch");
        });
        tests.Run("Cloud edge support retains a measured branch without inventing intermediate depths", () =>
        {
            var photo = new Photo { Width = 64, Height = 48, FocalPixels = 64 };
            var depths = Enumerable.Repeat(15f, 64 * 48).ToArray();
            depths[24 * 64 + 32] = 5;
            var view = new DepthView(photo, new CameraPose(), new DepthMap { Width = 64, Height = 48, Depth = depths });
            var branch = new V3(.2 * 5 / 64, .1 * 5 / 64, 5);
            Check(!view.TrySurfacePoint(branch, .01, out _), "Conservative mesh sampling still rejects a mixed footprint");
            Check(view.TrySurfacePoint(branch, .01, out var surface, preserveDepthEdges: true), "The measured branch owns most of this footprint");
            Check((surface - branch).Length < 1e-8, "Background depths must not pull the branch away from its measured position");
            Check(!view.TrySurfacePoint(branch * 2, .01, out _, preserveDepthEdges: true), "No surface exists midway between branch and background");
            var minority = new V3(.8 * 5 / 64, .8 * 5 / 64, 5);
            Check(!view.TrySurfacePoint(minority, .01, out _, preserveDepthEdges: true), "A tiny agreeing corner cannot support a whole pixel footprint");
            Check(!view.Observe(branch, .01).IsValid, "Cloud edge support does not relax fusion or free-space evidence");
            Array.Fill(depths, float.NaN);
            Check(!view.TrySurfacePoint(branch, .01, out _, preserveDepthEdges: true), "Non-finite samples provide no support");
        });
        tests.Run("Cloud batch planning bounds pooled scratch for large images and worker counts", () =>
        {
            var settings = new Settings { CloudWorkerThreads = 256, CloudBatchRows = 128 };
            var plan = planner.Plan(settings, 8192, 8192);
            Check(plan.Workers > 1 && plan.RowsPerBatch >= 1, "Parallel work remains available");
            Check(plan.MaximumScratchBytes <= 64 * 1024 * 1024, "Worker scratch stays within its budget including pool rounding");
        });
        tests.Run("Paged cloud batches preserve ordered samples, missing depths and previews", () =>
        {
            var root = Directory.CreateTempSubdirectory("echo-cloud-bulk-");
            try
            {
                var store = stores.Open(root.FullName);
                store.Init();
                var project = new ProjectData();
                project.Settings.CloudBatchRows = 7;
                project.Settings.CloudWorkerThreads = 2;
                var scene = new ReconstructionScene();
                var maps = MakePlane(store, project, scene);
                maps[0].Depth[500] = float.NaN;
                maps[1].Depth[200] = float.PositiveInfinity;
                var reference = builder.Build(store, project, scene, maps, default);
                using var session = new BulkDataSession(2 << 20, 8 << 20);
                foreach (var map in maps)
                {
                    var depths = session.Open(store.PathFor(map.ImageId + ".bin"), new FloatRecordCodec(), writable: true);
                    depths.AddRange(map.Depth);
                    map.Samples = new PagedDepthSamples(depths, map.Confidence);
                    map.Depth = [];
                }

                var output = session.Open(store.PathFor("points.bin"), new DenseRecordCodec(), writable: true);
                DenseCloudReport? preview = null;
                var cloud = builder.Build(store, project, scene, maps, default, preview: value => preview = value, samples: output);
                Check(reference.InputSamples == cloud.InputSamples, "Bulk reads must preserve depth validity");
                Check(reference.Samples.SequenceEqual(output), "Bulk writes must preserve every point and its ordering");
                Check(preview?.RetainedSamples == output.Count, "Preview must include the last partial batch");
            }
            finally
            {
                root.Delete(true);
            }
        });
        tests.Run("Cloud batches preserve ordered samples and publish progress only on the caller", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-cloud-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(root);
            store.Init();
            try
            {
                var project = new ProjectData();
                var scene = new ReconstructionScene();
                var maps = MakePlane(store, project, scene);
                project.Settings.CloudWorkerThreads = 1;
                var reference = builder.Build(store, project, scene, maps, default);
                var callerThread = Environment.CurrentManagedThreadId;
                foreach (var workers in new[] { 1, 2, 4 })
                {
                    foreach (var rows in new[] { 1, 7, 128 })
                    {
                        project.Settings.CloudWorkerThreads = workers;
                        project.Settings.CloudBatchRows = rows;
                        var completedRows = 0;
                        DenseCloudReport? lastPreview = null;
                        var cloud = builder.Build(store, project, scene, maps, default, update =>
                        {
                            Check(Environment.CurrentManagedThreadId == callerThread, "Progress is serialized on the caller");
                            Check(update.CompletedRows > completedRows, "Progress moves forward");
                            completedRows = update.CompletedRows;
                        }, preview =>
                        {
                            Check(Environment.CurrentManagedThreadId == callerThread, "Preview is serialized on the caller");
                            lastPreview = preview;
                        });
                        Check(reference.Samples.SequenceEqual(cloud.Samples), "Point order, coordinates, colours, views and confidence stay identical");
                        Check(reference.InputSamples == cloud.InputSamples, "Input counts stay identical");
                        Check(completedRows == 48 * maps.Count, "All rows reported");
                        Check(lastPreview?.RetainedSamples == cloud.Samples.Count, "Final preview contains the complete cloud count");
                    }
                }

                using var cancelled = new CancellationTokenSource();
                var callbacks = 0;
                try
                {
                    builder.Build(store, project, scene, maps, cancelled.Token, _ =>
                    {
                        callbacks++;
                        cancelled.Cancel();
                    });
                    throw new InvalidOperationException("Expected cancellation between batches");
                }
                catch (OperationCanceledException)
                {
                }

                Check(callbacks == 1, "No more progress callbacks after cancellation");
                var afterCancellation = builder.Build(store, project, scene, maps, default);
                Check(reference.Samples.SequenceEqual(afterCancellation.Samples), "Returned worker buffers remain safe to reuse");
                foreach (var camera in scene.Cameras)
                {
                    camera.Centre = [0, 0, 0];
                }

                try
                {
                    builder.Build(store, project, scene, maps, default);
                    throw new InvalidOperationException("Co-located cameras must not support a surface without parallax");
                }
                catch (EchoException error) when (error.ExitCode == 5)
                {
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });
    }

    private List<DepthMap> MakePlane(IProjectStore store, ProjectData project, ReconstructionScene scene)
    {
        var maps = new List<DepthMap>();
        for (var image = 0; image < 3; image++)
        {
            var id = "view" + image;
            var source = id + ".png";
            using var bitmap = new SKBitmap(64, 48);
            bitmap.Erase(new SKColor((byte)(image * 60), 80, 140));
            images.Save(bitmap, store.PathFor(source), SKEncodedImageFormat.Png);
            project.Images.Add(new Photo { Id = id, Source = source, Width = 64, Height = 48, FocalPixels = 64 });
            scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [image * .25, 0, 0] });
            var depth = new float[64 * 48];
            for (var index = 0; index < depth.Length; index++)
            {
                depth[index] = index % 7 == image ? 0 : 10;
            }

            maps.Add(new DepthMap { ImageId = id, Width = 64, Height = 48, Depth = depth, Confidence = new float[depth.Length] });
        }

        return maps;
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
