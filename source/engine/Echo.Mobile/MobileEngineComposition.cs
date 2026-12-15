using Echo.Matching;
using Echo.Lines;
using Echo.Optimization;
using Echo.Reconstruction;
using Echo.DenseCloud;
using Echo.Depth;
using Echo.Export;
using Echo.Fusion;
using Echo.Imaging;
using Echo.Infrastructure;
using Echo.Meshing;
using Echo.Simplification;
using Echo.Storage.Artifacts;
using Echo.Storage.Matching;
using Echo.Texturing;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;
using Echo.Texturing.Rasterization;
using Echo.Texturing.Seams;
using Echo.Compute;
using Echo.Compute.Metal;
using Echo.Depth.Metal;
using Echo.Telemetry;
using Echo.SurfaceCompletion;
using Echo.Meshing.Repair;
using Echo.Models;
using System.Text.Json.Serialization.Metadata;

namespace Echo.Mobile;

public sealed class MobileEngineComposition
{
    public IMobilePhotoSubsetPlanner CreatePhotoSubsetPlanner()
    {
        var images = new RasterImageService(new AtomicFileWriter(new ArtifactWriteObserver()));
        return new MobilePhotoSubsetPlanner(new Echo.Metadata.MetadataReader(), images, new Echo.Projects.PhotoDeduplicator(images));
    }

    public MobileCaptureGuidance CreateGuidance()
    {
        var images = new RasterImageService(new AtomicFileWriter(new ArtifactWriteObserver()));
        return new MobileCaptureGuidance(new FeatureMatcher(), new LineDetector(images));
    }

    public MobileProcessingJob Create(MobileAlignmentRequest request)
    {
        var policy = new MobileProcessingPolicy();
        var pacing = new MobileWorkPacing();
        var trace = new PerformanceTraceService(captureProcessMetrics: !OperatingSystem.IsIOS());
        var device = new MetalComputeDevice();
        var planner = new Echo.Resources.ProcessingResourcePlanner([new MetalHardwareProbe()]);
        var compute = new ComputeService([device], trace, planner: planner);
        var depthAcceleration = new MetalDepthCostAccelerator(trace);
        var bundle = new BundleAdjuster(new ManagedBundleLinearSolver(trace), trace, pacing, compute);
        var visual = new VisualReconstructor(bundle, compute, trace, maximumWorkers: MobileProcessingPolicy.MaximumWorkers, pacing: pacing);
        var reconstruction = new Reconstructor(bundle, visual, compute, trace, maximumWorkers: MobileProcessingPolicy.MaximumWorkers, pacing: pacing);
        var writes = new ArtifactWriteObserver();
        var files = new AtomicFileWriter(writes);
        var images = new RasterImageService(files);
        var exporter = new GlbWriter(files);
        var stages = new MobileStageWriter(images, exporter);
        var binary = new BinaryArtifactFiles(writes);
        var artifacts = new BulkArtifactStore(writes, new FeatureArtifactStore(binary), new MatchArtifactStore(binary));
        var cache = new MobileProcessingCache(artifacts, files);
        var timing = new MobileStageRunner(trace);
        var traceMetadata = (JsonTypeInfo<PerformanceTraceDocument>)new CoreJsonReadMetadata().GetTypeInfo(typeof(PerformanceTraceDocument))!;
        var traces = new MobilePerformanceTraceWriter(files, traceMetadata);
        var incremental = new MobileIncrementalAlignment(cache, reconstruction, visual);
        var processor = new MobileAlignmentProcessor(policy, new ImagePairSelector(), trace, new FeatureMatcher(compute, trace), incremental, cache, stages, timing, compute);
        if (request.Target != "alignment")
        {
            var depth = new DepthEstimator(images, [depthAcceleration], compute, trace, pacing);
            var clouds = new CloudBuilder(images, new CloudExecutionPlanner(planner), writes, compute, pacing);
            var profiles = new TextureProfilePacker(new TextureProfileBuilder());
            var packer = new TexturePatchPacker(profiles, new TextureGapPacker([], profiles, compute, trace));
            var layout = new TextureLayoutPlanner(new TexturePatchBuilder(new TextureChartOrienter()), packer);
            var texture = new TextureBaker(layout, new TextureRasterizer(images, new TexturePhotoRestorer(new MeshRaycasterFactory(), new LensFlareEstimator()), compute), images, new TextureSeamLeveler(images, compute), new Echo.Texturing.Reuse.TextureIslandReuser(packer));
            var surface = new MobileSurfaceProcessor(processor, depth, clouds, new DepthFusion(compute), new MeshBuilder(compute),
                new EdgeCollapse(planner), texture, exporter, stages,
                new PoissonSurfaceReconstructor(new PoissonSurfaceCodec(), new MobilePoissonWorker(new EmbeddedPoissonWorker()), maximumDepth: 8),
                new SurfaceDetailRefitter(), cache, timing, new PhotographSharpnessSource(images), new MobilePagingFactory(artifacts, planner));
            return new MobileProcessingJob(new MobileComputeProcessor(surface, compute, trace, traces, planner, pacing, depthAcceleration, device), request, pacing);
        }

        return new MobileProcessingJob(new MobileComputeProcessor(processor, compute, trace, traces, planner, pacing, depthAcceleration, device), request, pacing);
    }
}
