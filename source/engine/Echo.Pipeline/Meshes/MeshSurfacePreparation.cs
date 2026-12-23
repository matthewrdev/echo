using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Compute;
using Echo.Meshing;
using Echo.Meshing.Repair;
using Echo.Meshing.Visibility;
using Echo.Simplification;
using Echo.Meshing.Photographs;
using Echo.Meshing.Topology;
using Echo.Pipeline.Semantics;

namespace Echo.Pipeline.Meshes;

internal sealed class MeshSurfacePreparation : IMeshSurfacePreparation
{
    private readonly IMeshBuilder meshBuilder;
    private readonly IEdgeCollapse edgeCollapse;
    private readonly MeshVegetationProcessing vegetation;
    private readonly MeshSurfaceCompletion surfaceCompletion;
    private readonly MeshArtifactWriter writer;
    private readonly IComputeService compute;

    public MeshSurfacePreparation(IMeshBuilder meshBuilder,
        IEdgeCollapse edgeCollapse,
        MeshVegetationProcessing vegetation,
        MeshSurfaceCompletion surfaceCompletion,
        MeshArtifactWriter writer,
        IComputeService compute)
    {
        this.meshBuilder = meshBuilder;
        this.edgeCollapse = edgeCollapse;
        this.vegetation = vegetation;
        this.surfaceCompletion = surfaceCompletion;
        this.writer = writer;
        this.compute = compute;
    }

    public void Prepare(RunContext context, MeshStageInputs inputs, string dir, MeshProgress progress)
    {
        using var preparedWork = context.Work?.CreateScope();
        var project = context.ProcessingProject;
        var store = context.Store;
        var cancellation = context.Cancellation;
        var scene = inputs.Scene;
        var fusionPath = context.Artifact("fusion");
        var tiled = project.Settings.ProcessingKind == ProcessingKind.Lod;
        var faceLimit = project.Settings.FaceLimit;
        progress.Begin(MeshPhase.LoadInputs);
        context.ReportProgress(MeshStage.StageName, $"Processing RAM budget: {context.Resources.MemoryBytes / 1073741824.0:G4} GiB; shared page cache {context.Resources.CacheBytes / 1048576:N0} MiB. Storage mode: {context.Resources.Mode}.");
        using var planes = new SemanticPlaneLease(inputs.Semantics, context.Work, context.Cancellation,
            vegetation: true, rock: true, includeSky: true);
        var semantics = planes.Maps;
        var crop = new Echo.Geometry.RegionCropFilter(project.Settings.ExclusionRegions, project.Settings.GpsPolygons, scene.Origin);
        var volume = context.ReadData<FusedVolume>(store.PathFor(fusionPath + "/volume.json"));
        progress.Begin(MeshPhase.ExtractSurface);
        using var geometryBuffers = new MeshGeometryBuffers(preparedWork);
        var extracted = geometryBuffers.Replace(work => meshBuilder.Extract(volume, cancellation, work,
            message => context.ReportProgress(MeshStage.StageName, message), progress.Report, project.Settings.ComputeBackend));
        extracted = geometryBuffers.Replace(work => SurfaceExclusionFilter.Filter(extracted, crop, cancellation, work));
        var extractedFaces = extracted.Faces.Count;
        var cloudLabels = vegetation.LoadCloudSemantics(context, scene, semantics, volume.VoxelSize);
        extracted = vegetation.SimplifyBeforeBudget(context, extracted, geometryBuffers, cloudLabels, volume.VoxelSize, progress);
        var detailTolerance = volume.VoxelSize * .15;
        progress.Begin(MeshPhase.SimplifyGeometry);
        // Completion needs measured detail before the final model budget is spent.
        // A budget-driven pass can flatten an observed wall, after which neither
        // completion nor detail refitting has the original surface to recover.
        var preserveObservedDetail = project.Settings.MeshCompleteSurface;
        var trimBeforeBudget = !tiled && project.Settings.MeshBoundaryTrim != BoundaryTrimMode.Off;
        var observedFaceLimit = preserveObservedDetail || trimBeforeBudget ? extracted.Faces.Count : faceLimit;
        var reduced = geometryBuffers.Replace(work => edgeCollapse.Reduce(extracted, observedFaceLimit, cancellation, detailTolerance, work: work, progress: progress.Report));
        progress.Begin(MeshPhase.RepairObservedHoles);
        // Leave the shared memory budget available to regional collapse until
        // the first depth-dependent operation needs resident camera samples.
        var maps = inputs.Maps;
        using var depthContext = new MeshDepthContext(project, scene, maps, preparedWork, cancellation);
        meshBuilder.FillHoles(project, scene, maps, reduced, volume.VoxelSize, cancellation, preparedWork, progress.Report, depthContext);
        reduced = geometryBuffers.Replace(work => SurfaceExclusionFilter.Filter(reduced, depthContext.Crop, cancellation, work));
        if (!preserveObservedDetail && reduced.Faces.Count > faceLimit)
        {
            reduced = vegetation.SimplifyBeforeBudget(context, reduced, geometryBuffers, cloudLabels, volume.VoxelSize, progress);
            if (!trimBeforeBudget)
            {
                reduced = geometryBuffers.Replace(work => edgeCollapse.Reduce(reduced, faceLimit, cancellation, work: work, progress: progress.Report));
            }
        }

        if (tiled && !preserveObservedDetail)
        {
            RequireWorkingMeshBudget(reduced, faceLimit);
        }

        var preparation = new MeshPreparation(context, inputs, depthContext, geometryBuffers, preparedWork, semantics,
            volume.VoxelSize, progress, dir);
        var completion = surfaceCompletion.Complete(preparation, reduced, cloudLabels, detailTolerance);
        reduced = completion.Surface;
        context.ReportProgress(MeshStage.StageName, project.Settings.MeshCompleteSurface && project.Settings.MeshCloseInteriorHoles
            ? "Closing interior holes after visibility cleanup…" : "Repairing supported enclosed holes after visibility cleanup…");
        if (tiled)
        {
            RequireWorkingMeshBudget(reduced, faceLimit);
        }

        progress.Begin(MeshPhase.RepairFinalHoles);
        var finalRepair = meshBuilder.RepairFinalHoles(project, scene, maps, reduced, volume.VoxelSize, cancellation, preparedWork, progress.Report, depthContext);
        depthContext.InferredSurface = finalRepair.InferredSurface;
        depthContext.InferredTolerance = volume.VoxelSize * .5;
        writer.SaveInferredSurface(preparation, finalRepair);

        context.ReportProgress(MeshStage.StageName, $"Closed {finalRepair.RepairedHoles:N0} enclosed holes with {finalRepair.AddedFaces:N0} triangles.");
        var optimised = vegetation.Optimise(preparation, reduced);
        reduced = optimised.Surface;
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
            context.ReportProgress(MeshStage.StageName, $"Removed {excludedFaces:N0} triangles outside the crop selection after surface completion.");
        }

        // Subject selection can disconnect branches after the measurement
        // hull has been captured. Reapply the user's island policy to the
        // final visible mesh without altering that separate hull.
        var cropped = project.Settings.MeshBoundaryTrim.UsesSubjectField() && completion.BoundaryRemovedFaces > 0;
        var trimming = TrimIslands(preparation, reduced, cropped ? null : completion.Trimming);

        // Removed fragments must not continue to occlude photographs
        // of the surviving surface during source assignment.
        progress.Begin(MeshPhase.SelectPhotographs);
        var topology = SurfaceTopology.Measure(trimming.Surface, cancellation, preparedWork);
        context.ReportProgress(MeshStage.StageName, topology.Closed
            ? "Main hull is closed: zero boundary edges."
            : $"Main hull has {topology.BoundaryEdges:N0} open edges and {topology.InteriorHoles:N0} interior boundary loops. Crop cuts remain open.");
        var mesh = meshBuilder.AssignCameras(project, scene, maps, trimming.Surface, cancellation,
            retainUnobserved: true, operationProgress: progress.Report, work: preparedWork, depthContext: depthContext);
        var photographCoverage = SurfacePhotographCoverage.Measure(mesh, cancellation);
        context.ReportProgress(MeshStage.StageName, $"Photographs assigned to {photographCoverage.Faces - photographCoverage.InferredFaces:N0}/{photographCoverage.Faces:N0} triangles. Inferred colour covers {photographCoverage.InferredAreaPercent:F2}% of total surface area, including hidden and completed surfaces.");
        if (project.Settings.OptimiseVegetation)
        {
            using var vegetationWork = preparedWork?.CreateScope();
            var labels = SurfaceVegetationClassifier.Classify(mesh, project, scene, maps, semantics, cancellation, vegetationWork, progress.Report, compute, depthContext,
                canopyDepthTolerance: volume.VoxelSize * 8);
            var faces = SurfaceVegetationClassifier.FaceLabels(mesh, labels, cancellation);
            writer.SaveVegetation(dir, faces);
        }

        writer.Save(preparation, mesh, completion, optimised, finalRepair, trimming, topology, photographCoverage,
            extractedFaces, reduced.Faces.Count, excludedFaces, detailTolerance);
    }

    private SurfaceIslandTrimResult TrimIslands(MeshPreparation preparation, Surface reduced, SurfaceIslandTrimResult? completionTrimming)
    {
        var context = preparation.Context;
        var project = context.ProcessingProject;
        var progress = preparation.Progress;
        if (project.Settings.MeshIslandMode != IslandTrimMode.Off)
        {
            progress.Begin(MeshPhase.TrimIslands);
            context.ReportProgress(MeshStage.StageName, "Trimming disconnected islands after surface completion…");
        }

        // Removing unsupported bridges can split the scanned body into valid
        // pieces. Select the body before those cuts, then preserve its evidence.
        var trimming = completionTrimming == null
            ? SurfaceIslandTrimmer.Trim(reduced, project.Settings.MeshIslandMode,
                project.Settings.MeshIslandMinimumAreaPercent, context.Cancellation, preparation.Work, progress.Report)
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
            context.ReportProgress(MeshStage.StageName, $"Removed {trimming.RemovedComponents:N0} disconnected islands ({trimming.RemovedFaces:N0} triangles).");
        }

        return trimming;
    }

    private void RequireWorkingMeshBudget(Surface surface, int budget)
    {
        if (surface.Faces.Count > budget)
        {
            throw new EchoException($"The working mesh has {surface.Faces.Count:N0} triangles after simplification, exceeding its {budget:N0} triangle budget. Increase the working mesh budget or reduce the reconstruction region before generating LOD.", 5);
        }
    }
}
