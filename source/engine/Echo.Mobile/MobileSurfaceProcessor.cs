using Echo.Meshing.Boundary;
using Echo.Meshing.Repair;
using System.Security.Cryptography;
using Echo.DenseCloud;
using Echo.Depth;
using Echo.Export;
using Echo.Fusion;
using Echo.Meshing;
using Echo.Meshing.Visibility;
using Echo.Geometry;
using Echo.Models;
using Echo.Simplification;
using Echo.SurfaceCompletion;
using Echo.Texturing;
using Echo.Imaging;
using Echo.Storage.Resources;
using Echo.Storage.Records;

namespace Echo.Mobile;

public sealed class MobileSurfaceProcessor : IMobileProcessor
{
    private readonly MobileAlignmentProcessor alignment;
    private readonly IDepthEstimator depth;
    private readonly ICloudBuilder clouds;
    private readonly IDepthFusion fusion;
    private readonly IMeshBuilder meshes;
    private readonly IEdgeCollapse simplification;
    private readonly ITextureBaker textures;
    private readonly IGlbWriter exporter;
    private readonly MobileStageWriter stages;
    private readonly ISurfaceReconstructor completion;
    private readonly ISurfaceDetailRefitter detailRefitter;
    private readonly IMobileProcessingCache cache;
    private readonly MobileStageRunner timing;
    private readonly IPhotographSharpnessSource sharpness;
    private readonly IMobilePagingFactory paging;

    public MobileSurfaceProcessor(MobileAlignmentProcessor alignment, IDepthEstimator depth, ICloudBuilder clouds,
        IDepthFusion fusion, IMeshBuilder meshes, IEdgeCollapse simplification, ITextureBaker textures, IGlbWriter exporter, MobileStageWriter stages,
        ISurfaceReconstructor completion, ISurfaceDetailRefitter detailRefitter, IMobileProcessingCache cache, MobileStageRunner timing,
        IPhotographSharpnessSource sharpness, IMobilePagingFactory paging)
    {
        this.alignment = alignment;
        this.depth = depth;
        this.clouds = clouds;
        this.fusion = fusion;
        this.meshes = meshes;
        this.simplification = simplification;
        this.textures = textures;
        this.exporter = exporter;
        this.stages = stages;
        this.completion = completion;
        this.detailRefitter = detailRefitter;
        this.cache = cache;
        this.timing = timing;
        this.sharpness = sharpness;
        this.paging = paging;
    }

    public MobilePreview Process(MobileAlignmentRequest request, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        var capture = alignment.Align(request, progress, cancellation);
        using var pages = paging.Open(request.InputDirectory);
        var work = pages.Work;
        progress(new MobileJobStatus("running", "Disk-backed processing enabled · 64 MB shared page cache", Stage: "depth"));
        var paths = new MobileImagePaths(request.InputDirectory);
        var maps = timing.Run("depth", () => EstimateDepth(request, capture, paths, progress, cancellation, pages));
        capture.Preview.CompletedStages.Add("depth");
        if (request.Target == "depth")
        {
            return capture.Preview;
        }

        using var cloudWork = work.CreateScope();
        var cloud = timing.Run("cloud", () => BuildCloud(request, capture, paths, maps, progress, cancellation, cloudWork));
        capture.Preview.CompletedStages.Add("cloud");
        if (request.Target == "cloud")
        {
            return capture.Preview;
        }

        using var volumeWork = work.CreateScope();
        var volume = timing.Run("fusion", () => Fuse(request, capture, maps, cloud, progress, cancellation, volumeWork));
        capture.Preview.CompletedStages.Add("fusion");
        if (request.Target == "fusion")
        {
            return capture.Preview;
        }

        cloudWork.Dispose();
        var mesh = timing.Run("mesh", () =>
        {
            var result = BuildMesh(capture, maps, volume, paths, progress, cancellation, work);
            stages.Mesh(request.InputDirectory, result);
            return result;
        });
        volumeWork.Dispose();
        capture.Preview.CompletedStages.Add("mesh");
        if (request.Target == "mesh")
        {
            return capture.Preview;
        }

        var texturePath = Path.Combine(request.InputDirectory, "texture.jpg");
        var texture = timing.Run("texture", () =>
        {
            progress(new MobileJobStatus("running", "Baking photographic texture", Stage: "texture"));
            var result = textures.Bake(paths, capture.Project, capture.Scene, mesh, texturePath, cancellation,
                operationProgress: update => progress(new MobileJobStatus("texture", update)), writeAtlasVariants: false, work: work);
            if (request.Target == "texture")
            {
                WriteTexturedMesh(Path.Combine(request.InputDirectory, "stages", "texture.glb"), result, texturePath);
            }
            stages.Texture(request.InputDirectory, result);
            cancellation.ThrowIfCancellationRequested();
            return result;
        });

        capture.Preview.CompletedStages.Add("texture");
        if (request.Target == "texture")
        {
            return capture.Preview;
        }

        return timing.Run("export", () => Export(request, capture, texture, texturePath, progress, cancellation));
    }

    private DenseCloudData BuildCloud(MobileAlignmentRequest request, MobileAlignedCapture capture, MobileImagePaths paths,
        List<DepthMap> maps, Action<MobileJobStatus> progress, CancellationToken cancellation, WorkBuffers work)
    {
        progress(new MobileJobStatus("running", "Building dense point cloud", Stage: "cloud"));
        var cloud = clouds.Build(paths, capture.Project, capture.Scene, maps, cancellation,
            progress: update => progress(new MobileJobStatus("running", $"Photo {update.ImageNumber}/{update.TotalImages} · {update.RetainedPoints:N0} supported points", update.CompletedRows, update.TotalRows, "cloud", "rows")), samples: work.List(new DenseRecordCodec()));
        cancellation.ThrowIfCancellationRequested();
        if (cloud.Samples.Count == 0)
        {
            throw new EchoException("No consistent surface was found. Select more overlapping photographs or use desktop processing.", 2);
        }

        stages.Cloud(request.InputDirectory, capture.Preview, cloud, cancellation);
        return cloud;
    }

    private FusedVolume Fuse(MobileAlignmentRequest request, MobileAlignedCapture capture, List<DepthMap> maps,
        DenseCloudData cloud, Action<MobileJobStatus> progress, CancellationToken cancellation, WorkBuffers work)
    {
        progress(new MobileJobStatus("running", "Fusing depth maps into a surface", Stage: "fusion"));
        var requested = (long)request.Settings.FusionMemoryBudgetMb * 1024 * 1024;
        var available = work.Resources?.AvailableBytes ?? requested;
        var resources = new FusionResourcePlan(Math.Min(requested, available), request.Settings.FusionSamples);
        var volume = fusion.Fuse(capture.Project, capture.Scene, maps, cloud, resources, cancellation,
            operationProgress: update => progress(new MobileJobStatus("fusion", update)), work: work);
        stages.Fusion(request.InputDirectory, capture.Preview, volume, cancellation);
        return volume;
    }

    private Surface WriteTexturedMesh(string path, TextureResult texture, string texturePath)
    {
        var surface = texture.Surface ?? throw new EchoException("Texture baking did not produce a mesh.", 2);
        using var image = File.OpenRead(texturePath);
        exporter.Write(path, surface, texture.Uvs, image);
        return surface;
    }

    private MobilePreview Export(MobileAlignmentRequest request, MobileAlignedCapture capture, TextureResult texture,
        string texturePath, Action<MobileJobStatus> progress, CancellationToken cancellation)
    {
        progress(new MobileJobStatus("running", "Exporting textured model", Stage: "export"));
        var modelPath = Path.Combine(request.InputDirectory, "model.glb");
        var texturedMesh = WriteTexturedMesh(modelPath, texture, texturePath);
        cancellation.ThrowIfCancellationRequested();
        var preview = capture.Preview;
        preview.ModelBytes = new FileInfo(modelPath).Length;
        using (var model = File.OpenRead(modelPath))
        {
            preview.ModelSha256 = Convert.ToHexStringLower(SHA256.HashData(model));
        }

        preview.TriangleCount = texturedMesh.Faces.Count;
        preview.CompletedStages.Add("export");
        return preview;
    }

    private List<DepthMap> EstimateDepth(MobileAlignmentRequest request, MobileAlignedCapture capture, MobileImagePaths paths,
        Action<MobileJobStatus> progress, CancellationToken cancellation, MobilePagingSession pages)
    {
        var maps = new List<DepthMap>();
        var depthKey = MobileCacheFingerprint.Depth(request, capture.Checkpoint);
        foreach (var camera in capture.Scene.Cameras)
        {
            cancellation.ThrowIfCancellationRequested();
            progress(new MobileJobStatus("running", "Estimating depth maps", maps.Count, capture.Scene.Cameras.Count, "depth", "photos"));
            var key = MobileCacheFingerprint.Hash(depthKey + camera.ImageId);
            var cached = request.FinalRefinement ? null : cache.Read<DepthMap>(request, key);
            if (cached != null)
            {
                capture.Preview.Reuse.DepthMaps++;
                maps.Add(pages.PageDepth(cached, cancellation));
                stages.Depth(paths.Root, cached, cancellation);
                progress(new MobileJobStatus("running", "Reused unchanged depth map", maps.Count, capture.Scene.Cameras.Count, "depth", "photos"));
                continue;
            }
            maps.Add(depth.Estimate(paths, capture.Project, capture.Scene, camera, cancellation,
                maxWorkers: MobileProcessingPolicy.MaximumWorkers,
                progress: message => progress(new MobileJobStatus("running", $"Photo {maps.Count + 1}/{capture.Scene.Cameras.Count} · {message}", maps.Count, capture.Scene.Cameras.Count, "depth", "photos")),
                execution: execution =>
                {
                    capture.Preview.DepthExecutions.Add(execution);
                    progress(new MobileJobStatus("running", $"{execution.LevelWidth}px depth · {execution.ActualBackend} · {execution.AcceleratedSearches:N0} GPU searches"
                        + (execution.FallbackReason == null ? "" : $" · {execution.FallbackReason}"), Stage: "depth"));
                }));
            cache.Write(request, key, maps[^1], cancellation);
            stages.Depth(paths.Root, maps[^1], cancellation);
            maps[^1] = pages.PageDepth(maps[^1], cancellation);
        }

        return maps;
    }

    private Surface BuildMesh(MobileAlignedCapture capture, List<DepthMap> maps, FusedVolume volume, MobileImagePaths paths,
        Action<MobileJobStatus> progress, CancellationToken cancellation, WorkBuffers work)
    {
        progress(new MobileJobStatus("running", "Extracting surface mesh", Stage: "mesh"));
        var mesh = meshes.Extract(volume, cancellation, operationProgress: update => progress(new MobileJobStatus("mesh", update)), backend: capture.Project.Settings.ComputeBackend, work: work);
        var crop = new RegionCropFilter(capture.Project.Settings.ExclusionRegions, capture.Project.Settings.GpsPolygons, capture.Scene.Origin);
        mesh = SurfaceExclusionFilter.Filter(mesh, crop, cancellation, work);
        progress(new MobileJobStatus("running", "Reducing mesh detail", Stage: "mesh"));
        var settings = capture.Project.Settings;
        var trim = settings.MeshBoundaryTrim != BoundaryTrimMode.Off;
        if (settings.MeshCompleteSurface || !trim)
        {
            mesh = simplification.Reduce(mesh, settings.FaceLimit, cancellation, progress: update => progress(new MobileJobStatus("mesh", update)), work: work);
        }
        progress(new MobileJobStatus("running", "Repairing observed surface holes", Stage: "mesh"));
        meshes.FillHoles(capture.Project, capture.Scene, maps, mesh, volume.VoxelSize, cancellation, work: work);
        mesh = SurfaceVisibilityFilter.Filter(mesh, capture.Project, capture.Scene, maps, cancellation, work: work);
        var complete = settings.MeshCompleteSurface && SurfaceSupportFilter.HasGaps(mesh, cancellation);
        if (complete)
        {
            var observed = meshes.AssignCameras(capture.Project, capture.Scene, maps, mesh, cancellation, forCompletion: true, work: work);
            mesh = completion.Reconstruct(observed, capture.Scene, volume.VoxelSize, cancellation,
                message => progress(new MobileJobStatus("running", message, Stage: "mesh")), work: work);
            mesh = SurfaceExclusionFilter.Filter(mesh, crop, cancellation, work);
            using (var reference = new ObservedSurfaceIndex(observed, cancellation, work))
            {
                mesh = SurfaceSupportFilter.Filter(mesh, reference, volume.VoxelSize * 24, cancellation, work);
                mesh = detailRefitter.Refit(mesh, reference, volume.VoxelSize * 6.5, cancellation, work);
            }
        }

        if (trim)
        {
            progress(new MobileJobStatus("running", "Checking boundary support", Stage: "mesh"));
            using var depth = new MeshDepthContext(capture.Project, capture.Scene, maps, work, cancellation);
            mesh = SurfaceBoundaryTrimmer.Trim(mesh, depth, settings, volume.VoxelSize, cancellation, work);
        }

        if (complete)
        {
            mesh = simplification.Reduce(mesh, settings.FaceLimit, cancellation, volume.VoxelSize * .15, work: work);
            mesh = settings.MeshBoundaryTrim.UsesSubjectField()
                ? SurfaceVegetationVisibilityFilter.Filter(mesh, capture.Project, capture.Scene, maps,
                    new Dictionary<string, SemanticMap>(), volume.VoxelSize, cancellation, work)
                : SurfaceVisibilityFilter.Filter(mesh, capture.Project, capture.Scene, maps, cancellation, work: work);
            capture.Preview.Warnings.Add("Surface gaps were completed from surrounding observations; completed regions are inferred geometry.");
        }

        meshes.RepairFinalHoles(capture.Project, capture.Scene, maps, mesh, volume.VoxelSize, cancellation, work: work);
        mesh = SurfaceExclusionFilter.Filter(mesh, crop, cancellation, work);
        mesh = simplification.Reduce(mesh, capture.Project.Settings.FaceLimit, cancellation, work: work);
        if (settings.MeshBoundaryTrim.UsesSubjectField())
        {
            mesh = SurfaceIslandTrimmer.Trim(mesh, settings.MeshIslandMode, settings.MeshIslandMinimumAreaPercent, cancellation, work).Surface;
        }

        progress(new MobileJobStatus("running", "Selecting photographs for mesh faces", Stage: "mesh"));
        var photos = capture.Project.Images.ToDictionary(photo => photo.Id);
        var focus = new Dictionary<string, PhotographSharpnessMap>();
        foreach (var camera in capture.Scene.Cameras)
        {
            cancellation.ThrowIfCancellationRequested();
            focus[camera.ImageId] = sharpness.Read(paths.PathFor(photos[camera.ImageId].Source), cancellation);
        }

        using var depthContext = new MeshDepthContext(capture.Project, capture.Scene, maps, cancellation: cancellation) { Sharpness = focus };
        mesh = meshes.AssignCameras(capture.Project, capture.Scene, maps, mesh, cancellation,
            operationProgress: update => progress(new MobileJobStatus("mesh", update)), depthContext: depthContext, work: work);
        if (mesh.Faces.Count == 0)
        {
            throw new EchoException("No reliably photographed surface remains. Try a tighter overlapping photo selection.", 2);
        }

        return mesh;
    }
}
