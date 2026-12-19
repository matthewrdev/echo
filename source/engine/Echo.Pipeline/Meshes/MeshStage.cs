using System.Text.Json;
using Echo.Storage.Artifacts;
using Echo.Compute;
using Echo.DenseCloud;
using Echo.Infrastructure;
using Echo.Meshing.Photographs;
using Echo.Meshing.Repair;
using Echo.Meshing.Topology;
using Echo.Meshing.Visibility;
using Echo.Meshing;
using Echo.Models;
using Echo.Pipeline.Exporting;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Pipeline.Tiles;
using Echo.SceneSemantics;
using Echo.Simplification;
using Echo.SurfaceCompletion;

namespace Echo.Pipeline.Meshes;

/// <summary>Coordinates surface extraction, simplification, repair, optional completion and LOD preparation.</summary>
public sealed class MeshStage : IPipelineStage
{
    private readonly IFileOperations fileOperations;
    private readonly IJsonCodec jsonCodec;
    private readonly IMeshBuilder meshBuilder;
    private readonly IEdgeCollapse edgeCollapse;
    private readonly IPlyWriter plyWriter;
    private readonly ISurfaceReconstructor surfaceReconstructor;
    private readonly ISurfaceDetailRefitter detailRefitter;
    private readonly IComputeService? compute;
    private readonly ITileMeshProcessing tiles;
    private readonly ICheckpointPayloadCopier payloads;
    private readonly IMeshPhotographRefiner photographs;
    private readonly ICloudBuilder clouds;
    private readonly ICloudSemanticGridStore cloudSemantics;

    public MeshStage(IFileOperations fileOperations,
        IJsonCodec jsonCodec,
        IMeshBuilder meshBuilder,
        IEdgeCollapse edgeCollapse,
        IPlyWriter plyWriter,
        ISurfaceReconstructor surfaceReconstructor,
        ISurfaceDetailRefitter detailRefitter,
        ITileMeshProcessing tiles,
        ICheckpointPayloadCopier payloads,
        IMeshPhotographRefiner photographs,
        ICloudBuilder clouds,
        ICloudSemanticGridStore cloudSemantics,
        IComputeService? compute = null)
    {
        this.fileOperations = fileOperations;
        this.jsonCodec = jsonCodec;
        this.meshBuilder = meshBuilder;
        this.edgeCollapse = edgeCollapse;
        this.plyWriter = plyWriter;
        this.surfaceReconstructor = surfaceReconstructor;
        this.detailRefitter = detailRefitter;
        this.compute = compute;
        this.tiles = tiles;
        this.payloads = payloads;
        this.photographs = photographs;
        this.clouds = clouds;
        this.cloudSemantics = cloudSemantics;
    }

    public string Name => "mesh";
    public int Order => 6;

    public void Execute(RunContext context)
    {
        var project = context.ProcessingProject;
        var store = context.Store;
        var cancellation = context.Cancellation;
        var alignment = context.Artifact("alignment");
        var scene = context.Scene();
        var depthUnits = context.DepthUnits();
        var fusionPath = context.Artifact("fusion");
        var semanticsPath = project.Settings.OptimiseVegetation ? context.Artifact("semantics") : null;
        var meshInputs = new Dictionary<string, object?>
        {
            ["fusionPath"] = fusionPath,
            ["depthUnits"] = depthUnits,
            ["alignment"] = alignment,
            ["completionVersion"] = (project.Settings.MeshCompleteSurface ? 25 : 11)
                + (project.Settings.ExclusionRegions.Any(region => region.Shape == ExclusionShape.ProjectedHull) ? 1 : 0),
            ["meshCompleteSurface"] = project.Settings.MeshCompleteSurface,
            ["meshCloseInteriorHoles"] = project.Settings.MeshCloseInteriorHoles,
            ["meshMaximumHoleRadius"] = project.Settings.MeshMaximumHoleRadius,
            ["closeHull"] = project.Settings.MeshCompleteSurface && project.Settings.MeshCloseHull,
            ["exclusionRegions"] = project.Settings.ExclusionRegions,
            ["simplificationVersion"] = 15,
            ["computeBackend"] = project.Settings.ComputeBackend,
            ["computeImplementation"] = context.ComputeImplementation(ComputeOperation.Mesh),
            ["photographSelectionVersion"] = 4,
            ["vegetationVersion"] = 8,
            ["semanticsPath"] = semanticsPath,
            ["cloudPath"] = project.Settings.OptimiseVegetation ? context.Artifact("cloud") : null,
            ["cloudSemanticVersion"] = 1,
            ["optimiseVegetation"] = project.Settings.OptimiseVegetation,
            ["vegetationMeshToleranceMultiplier"] = project.Settings.VegetationMeshToleranceMultiplier,
            ["faceLimit"] = project.Settings.FaceLimit,
            ["meshIslandMode"] = project.Settings.MeshIslandMode,
            ["meshIslandMinimumAreaPercent"] = project.Settings.MeshIslandMinimumAreaPercent
        };
        var tiled = project.Settings.ProcessingKind == ProcessingKind.Lod;
        var faceLimit = project.Settings.FaceLimit;
        var preparedInputs = new Dictionary<string, object?>(meshInputs)
        {
            ["processingKind"] = project.Settings.ProcessingKind
        };
        if (tiled)
        {
            meshInputs["processingKind"] = ProcessingKind.Lod;
            meshInputs["tileGeometryVersion"] = 4;
            meshInputs["lodTriangleBudgets"] = LodTriangleBudgets.Resolve(project.Settings.LodDepth, faceLimit, project.Settings.LodTriangleBudgets);
            meshInputs["lodDepth"] = project.Settings.LodDepth;
        }

        // Model checkpoints from before the prepared-mesh cache contain the same
        // completed surface. Keep their identity available for photo-only refinement.
        var originalInputs = new Dictionary<string, object?>(meshInputs);
        meshInputs["photographRefinementVersion"] = 1;

        var meshVersion = project.Settings.MeshCompleteSurface
            ? "echo-0.1.0-surface28-parallel-poisson"
            : "echo-0.1.0-surface27-regional-recovery";
        var meshPath = context.Build("mesh", GpsCropFingerprint.Apply(meshInputs, project.Settings.GpsPolygons), dir =>
        {
            var progress = new MeshProgress(project.Settings, update => context.ReportOperation(Name, update));
            var prepared = context.Build(tiled ? "mesh-prepared" : "mesh",
                GpsCropFingerprint.Apply(tiled ? preparedInputs : originalInputs, project.Settings.GpsPolygons),
                folder => Prepare(context, folder, progress), algorithmVersion: meshVersion,
                sources: [fusionPath, .. depthUnits, alignment, semanticsPath]);
            var preparedDirectory = store.PathFor(prepared);
            // Sharpness refinement reads the immutable prepared geometry and writes
            // replacement buffers. Do not copy large files only to overwrite them.
            var replaced = new HashSet<string>(StringComparer.Ordinal) { "mesh.json", "mesh.ply" };
            foreach (var buffer in Directory.EnumerateFiles(preparedDirectory, "mesh-*.bin"))
            {
                replaced.Add(Path.GetFileName(buffer));
            }

            payloads.Copy(preparedDirectory, dir, cancellation, replaced);
            progress.Begin(MeshPhase.SelectPhotographs);
            var focus = photographs.Refine(context, dir, progress.Report, preparedDirectory);
            if (tiled)
            {
                var mesh = context.ReadData<Surface>(Path.Combine(dir, "mesh.json"));
                var maps = context.DepthMaps();
                var inferredPath = Path.Combine(dir, "inferred-surface.json");
                var report = jsonCodec.Read<JsonElement>(Path.Combine(dir, "mesh.report.json"));
                using var depthContext = new MeshDepthContext(project, scene, maps, context.Work, cancellation)
                {
                    Sharpness = focus,
                    InferredSurface = File.Exists(inferredPath) ? context.ReadData<Surface>(inferredPath) : null,
                    InferredTolerance = Math.Max(1e-6, report.GetProperty("voxelSize").GetDouble() * .5)
                };
                progress.Begin(MeshPhase.BuildLodTiles);
                tiles.Write(context, dir, mesh, maps, depthContext, progress.Report, prepared);
            }

            progress.Begin(MeshPhase.SaveMesh);
        }, algorithmVersion: meshVersion, sources: [fusionPath, .. depthUnits, alignment, semanticsPath]);
        context.Publish("mesh", meshPath);
    }

    private Surface SimplifyVegetationBeforeBudget(RunContext context, Surface surface, MeshGeometryBuffers buffers,
        CloudSemanticIndex? cloudLabels, double voxelSize, MeshProgress progress)
    {
        var project = context.ProcessingProject;
        if (cloudLabels == null)
        {
            return surface;
        }

        context.ReportProgress(Name, "Flattening vegetation before allocating the shared triangle budget…");
        using var work = context.Work?.CreateScope();
        var labels = cloudLabels.Label(surface, context.Cancellation, work);
        var originalFaces = surface.Faces.Count;
        context.ReportProgress(Name, $"Dense-cloud labels mark {labels.Count(value => value):N0}/{labels.Count:N0} vertices as vegetation before the face-budget cut.");
        var size = VegetationCanopyScale.Resolve(surface, labels, voxelSize,
            project.Settings.VegetationMeshToleranceMultiplier, context.Cancellation, project.Settings.FaceLimit);
        VegetationCanopyResult? canopy = null;
        surface = buffers.Replace(output =>
        {
            canopy = SurfaceVegetationCanopy.Rebuild(surface, labels, size, context.Cancellation, output, progress.Report);
            return canopy.Surface;
        });
        var tolerances = SurfaceVegetationClassifier.Tolerances(surface, canopy!.VegetationVertices, size,
            work, context.Cancellation, preserveOpenBoundaries: false);
        surface = buffers.Replace(output => edgeCollapse.Reduce(surface, surface.Faces.Count, context.Cancellation,
            vertexTolerances: tolerances, work: output, progress: progress.Report));
        context.ReportProgress(Name, $"Vegetation flattening removed {originalFaces - surface.Faces.Count:N0} triangles before the shared budget was applied.");
        return surface;
    }

    /// <summary>
    /// Builds, or reuses, the dense cloud's semantic grid. Each cloud point takes the label of
    /// the pixel it was measured from, so the grid is built once per cloud and labelling later
    /// meshes is a lookup instead of a projection and occlusion pass through every photograph.
    /// </summary>
    private CloudSemanticIndex? LoadCloudSemantics(RunContext context, ReconstructionScene scene,
        IReadOnlyDictionary<string, SemanticMap> semantics, double voxelSize)
    {
        var project = context.ProcessingProject;
        if (!project.Settings.OptimiseVegetation || semantics.Count == 0)
        {
            return null;
        }

        var cloudPath = context.Artifact("cloud");
        var semanticsPath = context.Artifact("semantics");
        var cellSize = voxelSize * 3;
        var inputs = new Dictionary<string, object?>
        {
            ["cloudPath"] = cloudPath,
            ["semanticsPath"] = semanticsPath,
            ["alignment"] = context.Artifact("alignment"),
            ["cellSize"] = cellSize,
            ["cloudSemanticVersion"] = 1
        };
        var artifact = context.Build("cloud-semantics", inputs, directory =>
        {
            var report = new DenseCloudReportCodec().Read(context.Store.PathFor(cloudPath + "/cloud.bin"), includePreview: false);
            var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId);
            var photos = project.Images.ToDictionary(photo => photo.Id);
            var sources = new CloudSemanticSource?[report.ImageIds.Count];
            for (var index = 0; index < sources.Length; index++)
            {
                sources[index] = CloudSource(photos, cameras, semantics, report.ImageIds[index]);
            }

            var accumulator = new CloudSemanticAccumulator(cellSize, sources);
            long streamed = 0;
            clouds.Stream(context.Store.PathFor(cloudPath + "/cloud.ply"), report, (samples, count) =>
            {
                accumulator.Add(samples, count, context.Cancellation);
                streamed += count;
                context.ReportProgress(Name, $"Labelling dense-cloud points from their source photographs · {streamed:N0}/{report.RetainedSamples:N0}",
                    (int)streamed, report.RetainedSamples, unit: "points");
            }, context.Cancellation);
            var grid = accumulator.Build();
            cloudSemantics.Write(Path.Combine(directory, "grid.bin"), grid, context.Cancellation);
            context.ReportProgress(Name, $"Labelled {accumulator.LabelledPoints:N0} of {streamed:N0} dense-cloud points into {grid.Keys.Length:N0} semantic cells.");
        }, sources: [cloudPath, semanticsPath]);
        // Record the grid on the run so viewers can show the dense cloud's labels.
        context.Publish("cloud-semantics", artifact);
        var index = new CloudSemanticIndex(cloudSemantics.Read(context.Store.PathFor(artifact + "/grid.bin"), context.Cancellation));
        context.ReportProgress(Name, $"Loaded {index.CellCount:N0} dense-cloud semantic cells for vegetation labelling.");
        return index;
    }

    private CloudSemanticSource? CloudSource(IReadOnlyDictionary<string, Photo> photos, IReadOnlyDictionary<string, CameraPose> cameras,
        IReadOnlyDictionary<string, SemanticMap> semantics, string imageId)
    {
        CameraPose? camera = null;
        SemanticMap? map = null;
        Photo? photo = null;
        var available = cameras.TryGetValue(imageId, out camera) && semantics.TryGetValue(imageId, out map)
            && photos.TryGetValue(imageId, out photo);
        if (!available)
        {
            return null;
        }

        return new CloudSemanticSource(new Echo.Geometry.CameraProjector(photo!, camera!), photo!.Width, photo.Height, map!);
    }

    private void Prepare(RunContext context, string dir, MeshProgress progress)
    {
        using var preparedWork = context.Work?.CreateScope();
        var project = context.ProcessingProject;
        var store = context.Store;
        var cancellation = context.Cancellation;
        var scene = context.Scene();
        var fusionPath = context.Artifact("fusion");
        var semanticUnits = project.Settings.OptimiseVegetation
            ? context.ReadArtifact<Dictionary<string, string>>("semantics", "units.json") : [];
        var tiled = project.Settings.ProcessingKind == ProcessingKind.Lod;
        var faceLimit = project.Settings.FaceLimit;
        progress.Begin(MeshPhase.LoadInputs);
        context.ReportProgress(Name, $"Processing RAM budget: {context.Resources.MemoryBytes / 1073741824.0:G4} GiB; shared page cache {context.Resources.CacheBytes / 1048576:N0} MiB. Storage mode: {context.Resources.Mode}.");
        var sourceMaps = semanticUnits.ToDictionary(pair => pair.Key,
            pair => context.ReadData<SemanticMap>(store.PathFor(pair.Value + "/semantics.json")));
        using var planes = new SemanticPlaneLease(sourceMaps, context.Work, context.Cancellation,
            vegetation: true, rock: true, includeSky: true);
        var semantics = planes.Maps;
        var crop = new Echo.Geometry.RegionCropFilter(project.Settings.ExclusionRegions, project.Settings.GpsPolygons, scene.Origin);
        var volume = context.ReadData<FusedVolume>(store.PathFor(fusionPath + "/volume.json"));
        progress.Begin(MeshPhase.ExtractSurface);
        using var geometryBuffers = new MeshGeometryBuffers(preparedWork);
        var extracted = geometryBuffers.Replace(work => meshBuilder.Extract(volume, cancellation, work,
            message => context.ReportProgress(Name, message), progress.Report, project.Settings.ComputeBackend));
        extracted = geometryBuffers.Replace(work => SurfaceExclusionFilter.Filter(extracted, crop, cancellation, work));
        var extractedFaces = extracted.Faces.Count;
        var cloudLabels = LoadCloudSemantics(context, scene, semantics, volume.VoxelSize);
        extracted = SimplifyVegetationBeforeBudget(context, extracted, geometryBuffers, cloudLabels, volume.VoxelSize, progress);
        var detailTolerance = volume.VoxelSize * .15;
        progress.Begin(MeshPhase.SimplifyGeometry);
        // Completion needs measured detail before the final model budget is spent.
        // A budget-driven pass can flatten an observed wall, after which neither
        // completion nor detail refitting has the original surface to recover.
        var preserveObservedDetail = project.Settings.MeshCompleteSurface;
        var observedFaceLimit = preserveObservedDetail ? extracted.Faces.Count : faceLimit;
        var reduced = geometryBuffers.Replace(work => edgeCollapse.Reduce(extracted, observedFaceLimit, cancellation, detailTolerance, work: work, progress: progress.Report));
        progress.Begin(MeshPhase.RepairObservedHoles);
        // Leave the shared memory budget available to regional collapse until
        // the first depth-dependent operation needs resident camera samples.
        var maps = context.DepthMaps();
        using var depthContext = new MeshDepthContext(project, scene, maps, preparedWork, cancellation);
        meshBuilder.FillHoles(project, scene, maps, reduced, volume.VoxelSize, cancellation, preparedWork, progress.Report, depthContext);
        reduced = geometryBuffers.Replace(work => SurfaceExclusionFilter.Filter(reduced, depthContext.Crop, cancellation, work));
        if (!preserveObservedDetail && reduced.Faces.Count > faceLimit)
        {
            reduced = SimplifyVegetationBeforeBudget(context, reduced, geometryBuffers, cloudLabels, volume.VoxelSize, progress);
            reduced = geometryBuffers.Replace(work => edgeCollapse.Reduce(reduced, faceLimit, cancellation, work: work, progress: progress.Report));
        }

        if (tiled && !preserveObservedDetail)
        {
            RequireWorkingMeshBudget(reduced, faceLimit);
        }

        progress.Begin(MeshPhase.CompleteSurface);
        context.ReportProgress(Name, "Removing surfaces contradicted by visible depth rays…");
        var facesBeforeVisibility = reduced.Faces.Count;
        reduced = geometryBuffers.Replace(work => SurfaceVisibilityFilter.Filter(reduced, project, scene, maps, cancellation, work, progress.Report, compute, depthContext));
        var rejectedBeforeCompletion = facesBeforeVisibility - reduced.Faces.Count;
        var rejectedAfterCompletion = 0;
        SurfaceIslandTrimResult? completionTrimming = null;
        context.ReportProgress(Name, $"Rejected {rejectedBeforeCompletion:N0} triangles contradicted by observed empty space.");
        progress.Report(new OperationProgress("Find surface gaps", project.Settings.MeshCompleteSurface
            ? "Checking the surface for gaps…" : "Inferred surface completion is disabled."));
        var completed = project.Settings.MeshCompleteSurface
            && (project.Settings.MeshCloseHull || SurfaceSupportFilter.HasGaps(reduced, cancellation, preparedWork));
        if (completed)
        {
            progress.Report(new OperationProgress("Completion photograph selection", "Selecting photographs for surface completion…"));
            using var observedWork = preparedWork?.CreateScope();
            var observed = meshBuilder.AssignCameras(project, scene, maps, reduced, cancellation,
                operationProgress: progress.Report, work: observedWork, forCompletion: true, depthContext: depthContext);
            using var completionBuffers = new MeshGeometryBuffers(preparedWork);
            progress.Report(new OperationProgress("Surface reconstruction", "Reconstructing missing surface…"));
            // A finer octree roughly quadruples the surface work per level.
            // Keep the full resolution for tiled and higher-budget reconstructions.
            var depthLimit = !tiled && faceLimit <= 400_000 ? 10 : 12;
            var reconstructed = completionBuffers.Replace(work => surfaceReconstructor.Reconstruct(observed, scene, volume.VoxelSize, cancellation,
                message => context.ReportProgress(Name, message), context.Memory, work, depthLimit));
            reconstructed = completionBuffers.Replace(work => SurfaceExclusionFilter.Filter(reconstructed, depthContext.Crop, cancellation, work));
            reconstructed = completionBuffers.Replace(work =>
            {
                completionTrimming = SurfaceIslandTrimmer.Trim(reconstructed, project.Settings.MeshIslandMode,
                    project.Settings.MeshIslandMinimumAreaPercent, cancellation, work, progress.Report);
                return completionTrimming.Surface;
            });
            using var reference = new ObservedSurfaceIndex(observed, cancellation, observedWork);
            if (project.Settings.MeshCloseHull)
            {
                PrepareMeasurementHull(context, dir, reconstructed, reference, cloudLabels, volume.VoxelSize, progress, preparedWork);
            }

            // Spend the visible model's face budget on the scanned surface.
            // The optional measurement shell has its own reduction so requesting
            // it cannot change the visible model's geometry or available detail.
            reconstructed = completionBuffers.Replace(work => SurfaceSupportFilter.Filter(reconstructed, reference,
                volume.VoxelSize * 24, cancellation, work, progress.Report));
            progress.Report(new OperationProgress("Restore observed detail", "Restoring observed detail on the completed surface…"));
            reconstructed = completionBuffers.Replace(work => detailRefitter.Refit(reconstructed, reference, volume.VoxelSize * 6.5, cancellation, work));
            reconstructed = SimplifyVegetationBeforeBudget(context, reconstructed, completionBuffers, cloudLabels, volume.VoxelSize, progress);
            context.ReportProgress(Name, "Adapting the completed surface to its geometric detail…");
            reconstructed = completionBuffers.Replace(work => edgeCollapse.Reduce(reconstructed, faceLimit, cancellation, detailTolerance, work: work, progress: progress.Report));
            // A measurement shell may extend behind and below the scan. Retain it
            // separately; requesting closure must never disable visible-model evidence.
            context.ReportProgress(Name, "Restricting visible completion to the scanned neighbourhood…");
            reduced = geometryBuffers.Replace(work => SurfaceSupportFilter.Filter(reconstructed, reference, volume.VoxelSize * 24, cancellation, work, progress.Report));
            context.ReportProgress(Name, "Checking completed surfaces against observed empty space…");
            facesBeforeVisibility = reduced.Faces.Count;
            reduced = geometryBuffers.Replace(work => SurfaceVegetationVisibilityFilter.Filter(reduced, project, scene, maps,
                semantics, volume.VoxelSize, cancellation, work, progress.Report, compute, depthContext));
            rejectedAfterCompletion = facesBeforeVisibility - reduced.Faces.Count;
            context.ReportProgress(Name, $"Rejected {rejectedAfterCompletion:N0} completed triangles contradicted by observed empty space.");
        }

        if (preserveObservedDetail && !completed && reduced.Faces.Count > faceLimit)
        {
            reduced = geometryBuffers.Replace(work => edgeCollapse.Reduce(reduced, faceLimit, cancellation, work: work, progress: progress.Report));
        }

        context.ReportProgress(Name, project.Settings.MeshCompleteSurface && project.Settings.MeshCloseInteriorHoles
            ? "Closing interior holes after visibility cleanup…" : "Repairing supported enclosed holes after visibility cleanup…");
        if (tiled)
        {
            RequireWorkingMeshBudget(reduced, faceLimit);
        }

        progress.Begin(MeshPhase.RepairFinalHoles);
        var finalRepair = meshBuilder.RepairFinalHoles(project, scene, maps, reduced, volume.VoxelSize, cancellation, preparedWork, progress.Report, depthContext);
        depthContext.InferredSurface = finalRepair.InferredSurface;
        depthContext.InferredTolerance = volume.VoxelSize * .5;
        if (finalRepair.InferredSurface != null)
        {
            fileOperations.AtomicData(Path.Combine(dir, "inferred-surface.json"), finalRepair.InferredSurface, cancellation);
        }

        context.ReportProgress(Name, $"Closed {finalRepair.RepairedHoles:N0} enclosed holes with {finalRepair.AddedFaces:N0} triangles.");
        var vegetationRemovedFaces = 0;
        VegetationCanopyResult? canopy = null;
        var canopyCellSize = volume.VoxelSize * project.Settings.VegetationMeshToleranceMultiplier;
        var vegetationHoleRepair = new SurfaceHoleRepairResult(0, 0);
        if (project.Settings.OptimiseVegetation)
        {
            context.ReportProgress(Name, "Allocating fewer triangles to vegetation confirmed by multiple visible photographs…");
            progress.Begin(MeshPhase.OptimiseVegetation);
            using var vegetationWork = preparedWork?.CreateScope();
            var labels = SurfaceVegetationClassifier.Classify(reduced, project, scene, maps, semantics, cancellation, vegetationWork, progress.Report, compute, depthContext,
                canopyDepthTolerance: volume.VoxelSize * 8);
            if (finalRepair.InferredSurface != null)
            {
                labels = SurfaceInferredRegions.PreserveGeometry(reduced, labels, finalRepair.InferredSurface,
                    depthContext.InferredTolerance, cancellation, vegetationWork);
            }

            context.ReportProgress(Name, "Filling bounded vegetation gaps confirmed by visible photographs…");
            vegetationHoleRepair = SurfaceVegetationHoleRepair.Fill(reduced, labels, project, scene, maps, semantics,
                volume.VoxelSize, cancellation, vegetationWork, progress.Report, depthContext);
            context.ReportProgress(Name, $"Closed {vegetationHoleRepair.RepairedHoles:N0} vegetation holes with {vegetationHoleRepair.AddedFaces:N0} inferred triangles.");
            var before = reduced.Faces.Count;
            canopyCellSize = VegetationCanopyScale.Resolve(reduced, labels, volume.VoxelSize,
                project.Settings.VegetationMeshToleranceMultiplier, cancellation, faceLimit);
            context.ReportProgress(Name, $"Approximating vegetation canopy on a {canopyCellSize:F3}-unit grid…");
            reduced = geometryBuffers.Replace(work =>
            {
                canopy = SurfaceVegetationCanopy.Rebuild(reduced, labels, canopyCellSize, cancellation, work, progress.Report);
                return canopy.Surface;
            });
            labels = canopy!.VegetationVertices;
            var tolerances = SurfaceVegetationClassifier.Tolerances(reduced, labels, canopyCellSize, vegetationWork, cancellation, preserveOpenBoundaries: false);
            progress.Report(new OperationProgress("Vegetation simplification", "Simplifying vegetation…"));
            reduced = geometryBuffers.Replace(work => edgeCollapse.Reduce(reduced, reduced.Faces.Count, cancellation, vertexTolerances: tolerances, work: work, progress: progress.Report));
            vegetationRemovedFaces = before - reduced.Faces.Count;
            context.ReportProgress(Name, $"Removed {vegetationRemovedFaces:N0} vegetation triangles; rock and material boundaries remain fixed.");
        }

        if (reduced.Faces.Count > faceLimit)
        {
            reduced = geometryBuffers.Replace(work => edgeCollapse.Reduce(reduced, faceLimit, cancellation, work: work, progress: progress.Report));
        }

        if (tiled)
        {
            RequireWorkingMeshBudget(reduced, faceLimit);
        }

        var facesBeforeExclusions = reduced.Faces.Count;
        reduced = geometryBuffers.Replace(work => SurfaceExclusionFilter.Filter(reduced, depthContext.Crop, cancellation, work));
        var excludedFaces = facesBeforeExclusions - reduced.Faces.Count;
        if (depthContext.Crop.HasRegions)
        {
            context.ReportProgress(Name, $"Removed {excludedFaces:N0} triangles outside the crop selection after surface completion.");
        }

        if (project.Settings.MeshIslandMode != IslandTrimMode.Off)
        {
            progress.Begin(MeshPhase.TrimIslands);
            context.ReportProgress(Name, "Trimming disconnected islands after surface completion…");
        }

        // Removing unsupported bridges can split the scanned body into valid
        // pieces. Select the body before those cuts, then preserve its evidence.
        var trimming = completionTrimming == null
            ? SurfaceIslandTrimmer.Trim(reduced, project.Settings.MeshIslandMode,
                project.Settings.MeshIslandMinimumAreaPercent, cancellation, preparedWork, progress.Report)
            : new SurfaceIslandTrimResult
            {
                Surface = reduced,
                InputComponents = completionTrimming.InputComponents,
                RemovedComponents = completionTrimming.RemovedComponents,
                RemovedFaces = completionTrimming.RemovedFaces,
                RemovedArea = completionTrimming.RemovedArea
            };
        if (trimming.InputComponents.HasValue)
        {
            context.ReportProgress(Name, $"Removed {trimming.RemovedComponents:N0} disconnected islands ({trimming.RemovedFaces:N0} triangles).");
        }
        // Removed fragments must not continue to occlude photographs
        // of the surviving surface during source assignment.
        progress.Begin(MeshPhase.SelectPhotographs);
        var topology = SurfaceTopology.Measure(trimming.Surface, cancellation, preparedWork);
        context.ReportProgress(Name, topology.Closed
            ? "Main hull is closed: zero boundary edges."
            : $"Main hull has {topology.BoundaryEdges:N0} open edges and {topology.InteriorHoles:N0} interior boundary loops. Crop cuts remain open.");
        var mesh = meshBuilder.AssignCameras(project, scene, maps, trimming.Surface, cancellation,
            retainUnobserved: true, operationProgress: progress.Report, work: preparedWork, depthContext: depthContext);
        var photographCoverage = SurfacePhotographCoverage.Measure(mesh, cancellation);
        context.ReportProgress(Name, $"Photographs assigned to {photographCoverage.Faces - photographCoverage.InferredFaces:N0}/{photographCoverage.Faces:N0} triangles. Inferred colour covers {photographCoverage.InferredAreaPercent:F2}% of total surface area, including hidden and completed surfaces.");
        if (project.Settings.OptimiseVegetation)
        {
            using var vegetationWork = preparedWork?.CreateScope();
            var labels = SurfaceVegetationClassifier.Classify(mesh, project, scene, maps, semantics, cancellation, vegetationWork, progress.Report, compute, depthContext,
                canopyDepthTolerance: volume.VoxelSize * 8);
            var faces = SurfaceVegetationClassifier.FaceLabels(mesh, labels, cancellation);
            fileOperations.AtomicWrite(Path.Combine(dir, "vegetation.bin"), stream => new FaceFlagsCodec().Write(stream, faces));
        }

        progress.Report(new OperationProgress("Checkpoint prepared mesh", "Saving the prepared surface so LOD construction can resume…"));
        fileOperations.AtomicData(Path.Combine(dir, "mesh.json"), mesh, cancellation);
        plyWriter.Write(Path.Combine(dir, "mesh.ply"), mesh.Vertices, mesh.Faces);
        fileOperations.AtomicJson(Path.Combine(dir, "mesh.report.json"), new
        {
            vegetationRemovedFaces,
            vegetationHoleRepair,
            vegetationCanopy = new
            {
                cellSize = canopyCellSize,
                removedFaces = canopy?.RemovedFaces ?? 0,
                mergedVertices = canopy?.MergedVertices ?? 0,
                rejectedCells = canopy?.RejectedCells ?? 0
            },
            excludedFaces,
            extractedFaces,
            reducedFaces = reduced.Faces.Count,
            texturedFaces = mesh.Faces.Count,
            inferredColourFaces = photographCoverage.InferredFaces,
            photographCoverage,
            requestedFaceLimit = project.Settings.FaceLimit,
            faceLimitScope = "whole model",
            volume.VoxelSize,
            detailTolerance,
            completed,
            completionEnabled = project.Settings.MeshCompleteSurface,
            closeInteriorHoles = project.Settings.MeshCloseInteriorHoles,
            maximumHoleRadius = project.Settings.MeshMaximumHoleRadius,
            closeHull = false,
            measurementHull = completed && project.Settings.MeshCloseHull,
            hullArtifact = completed && project.Settings.MeshCloseHull ? "hull.json" : null,
            topology,
            visibilityFiltering = new
            {
                rejectedBeforeCompletion,
                rejectedAfterCompletion
            },
            finalHoleRepair = finalRepair,
            completionDistance = completed ? volume.VoxelSize * 24 : 0,
            islandTrimming = new
            {
                mode = project.Settings.MeshIslandMode,
                beforeEvidenceClipping = completionTrimming != null,
                minimumAreaPercent = project.Settings.MeshIslandMinimumAreaPercent,
                trimming.InputComponents,
                trimming.RemovedComponents,
                trimming.RemovedFaces,
                trimming.RemovedArea
            },
            method = completed
                ? "Visibility-constrained screened Poisson completion, adaptive simplification and graph-cut photographic view selection"
                : "Observed surface extraction, supported hole repair, adaptive simplification and graph-cut photographic view selection",
            note = completed
                ? "Completed regions are inferred geometry. Distant extrapolation and surfaces contradicted by visible depth rays are removed before optional interior-hole closure. Interior-hole closure can infer patches where depth is missing, but cannot override coherent empty-space evidence. Any requested measurement hull is saved separately and is not part of the visible model."
                : "No inferred surface completion was applied. Small local holes may be repaired; missing and occluded depths remain neutral."
        });
    }

    private void PrepareMeasurementHull(RunContext context, string directory, Surface surface, ObservedSurfaceIndex observed,
        CloudSemanticIndex? cloudLabels, double voxelSize, MeshProgress progress, Echo.Storage.Resources.WorkBuffers? work)
    {
        using var buffers = new MeshGeometryBuffers(work);
        var hull = buffers.Replace(output => detailRefitter.Refit(surface, observed, voxelSize * 6.5, context.Cancellation, output));
        hull = SimplifyVegetationBeforeBudget(context, hull, buffers, cloudLabels, voxelSize, progress);
        hull = buffers.Replace(output => edgeCollapse.Reduce(hull, context.Run.Snapshot.Settings.FaceLimit, context.Cancellation,
            voxelSize * .15, work: output, progress: progress.Report));
        progress.Report(new OperationProgress("Save measurement hull", "Measuring and saving the separate measurement hull…"));
        SaveMeasurementHull(context, directory, hull, work);
        context.Trace.EndOperation();
    }

    private void SaveMeasurementHull(RunContext context, string directory, Surface surface,
        Echo.Storage.Resources.WorkBuffers? work)
    {
        using var hullWork = work?.CreateScope();
        var hull = surface;
        var topology = SurfaceTopology.Measure(hull, context.Cancellation, hullWork);
        fileOperations.AtomicData(Path.Combine(directory, "hull.json"), hull, context.Cancellation);
        fileOperations.AtomicJson(Path.Combine(directory, "hull.report.json"), new
        {
            surfaceKind = "inferredHull",
            topology,
            note = "Separate inferred shell for explicit volume inspection. Includes unobserved back and bottom surfaces; its volume is not a surveyed quantity. Crop cuts can leave this shell open."
        });
        context.ReportProgress(Name, $"Saved a separate measurement hull with {hull.Faces.Count:N0} triangles and {topology.BoundaryEdges:N0} open edges.");
    }

    private void RequireWorkingMeshBudget(Surface surface, int budget)
    {
        if (surface.Faces.Count > budget)
        {
            throw new EchoException($"The working mesh has {surface.Faces.Count:N0} triangles after simplification, exceeding its {budget:N0} triangle budget. Increase the working mesh budget or reduce the reconstruction region before generating LOD.", 5);
        }
    }

}
