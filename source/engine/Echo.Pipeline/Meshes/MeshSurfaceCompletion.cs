using Echo.Meshing.Boundary;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Compute;
using Echo.Meshing;
using Echo.Meshing.Repair;
using Echo.Meshing.Visibility;
using Echo.Simplification;
using Echo.SurfaceCompletion;

namespace Echo.Pipeline.Meshes;

internal sealed class MeshSurfaceCompletion
{
    private readonly IMeshBuilder meshBuilder;
    private readonly IEdgeCollapse edgeCollapse;
    private readonly ISurfaceReconstructor surfaceReconstructor;
    private readonly ISurfaceDetailRefitter detailRefitter;
    private readonly MeshVegetationProcessing vegetation;
    private readonly MeshArtifactWriter writer;
    private readonly IComputeService compute;

    public MeshSurfaceCompletion(IMeshBuilder meshBuilder,
        IEdgeCollapse edgeCollapse,
        ISurfaceReconstructor surfaceReconstructor,
        ISurfaceDetailRefitter detailRefitter,
        MeshVegetationProcessing vegetation,
        MeshArtifactWriter writer,
        IComputeService compute)
    {
        this.meshBuilder = meshBuilder;
        this.edgeCollapse = edgeCollapse;
        this.surfaceReconstructor = surfaceReconstructor;
        this.detailRefitter = detailRefitter;
        this.vegetation = vegetation;
        this.writer = writer;
        this.compute = compute;
    }

    public MeshCompletionResult Complete(MeshPreparation preparation, Surface reduced, CloudSemanticIndex? cloudLabels, double detailTolerance)
    {
        var context = preparation.Context;
        var project = context.ProcessingProject;
        var scene = preparation.Inputs.Scene;
        var maps = preparation.Inputs.Maps;
        var cancellation = context.Cancellation;
        var progress = preparation.Progress;
        var depthContext = preparation.Depth;
        var geometryBuffers = preparation.Buffers;
        var preparedWork = preparation.Work;
        var semantics = preparation.Semantics;
        var faceLimit = project.Settings.FaceLimit;
        var voxelSize = preparation.VoxelSize;
        var tiled = project.Settings.ProcessingKind == ProcessingKind.Lod;

        progress.Begin(MeshPhase.CompleteSurface);
        context.ReportProgress(MeshStage.StageName, "Removing surfaces contradicted by visible depth rays…");
        var facesBeforeVisibility = reduced.Faces.Count;
        reduced = geometryBuffers.Replace(work => SurfaceVisibilityFilter.Filter(reduced, project, scene, maps, cancellation, work, progress.Report, compute, depthContext));
        var rejectedBeforeCompletion = facesBeforeVisibility - reduced.Faces.Count;
        var rejectedAfterCompletion = 0;
        var boundaryRemoved = 0;
        SurfaceIslandTrimResult? completionTrimming = null;
        context.ReportProgress(MeshStage.StageName, $"Rejected {rejectedBeforeCompletion:N0} triangles contradicted by observed empty space.");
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
            var reconstructed = completionBuffers.Replace(work => surfaceReconstructor.Reconstruct(observed, scene, voxelSize, cancellation,
                message => context.ReportProgress(MeshStage.StageName, message), context.Memory, work, depthLimit));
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
                PrepareMeasurementHull(context, preparation.Directory, reconstructed, reference, cloudLabels, voxelSize, progress, preparedWork);
            }

            // Spend the visible model's face budget on the scanned surface.
            // The optional measurement shell has its own reduction so requesting
            // it cannot change the visible model's geometry or available detail.
            reconstructed = completionBuffers.Replace(work => SurfaceSupportFilter.Filter(reconstructed, reference,
                voxelSize * 24, cancellation, work, progress.Report));
            progress.Report(new OperationProgress("Restore observed detail", "Restoring observed detail on the completed surface…"));
            reconstructed = completionBuffers.Replace(work => detailRefitter.Refit(reconstructed, reference, voxelSize * 6.5, cancellation, work));
            reconstructed = TrimBoundary(reconstructed, completionBuffers);
            reconstructed = vegetation.SimplifyBeforeBudget(context, reconstructed, completionBuffers, cloudLabels, voxelSize, progress);
            context.ReportProgress(MeshStage.StageName, "Adapting the completed surface to its geometric detail…");
            reconstructed = completionBuffers.Replace(work => edgeCollapse.Reduce(reconstructed, faceLimit, cancellation, detailTolerance, work: work, progress: progress.Report));
            if (!tiled && maps.Count >= 3)
            {
                context.ReportProgress(MeshStage.StageName, "Fitting the simplified surface to overlapping depth maps…");
                reconstructed = completionBuffers.Replace(work => detailRefitter.FitDepth(reconstructed, depthContext,
                    voxelSize, project.Settings.CloudDepthTolerance, cancellation, work));
                reconstructed = completionBuffers.Replace(work => SurfaceExclusionFilter.Filter(reconstructed, depthContext.Crop, cancellation, work));
            }

            // A measurement shell may extend behind and below the scan. Retain it
            // separately; requesting closure must never disable visible-model evidence.
            context.ReportProgress(MeshStage.StageName, "Restricting visible completion to the scanned neighbourhood…");
            reduced = geometryBuffers.Replace(work => SurfaceSupportFilter.Filter(reconstructed, reference, voxelSize * 24, cancellation, work, progress.Report));
            context.ReportProgress(MeshStage.StageName, "Checking completed surfaces against observed empty space…");
            facesBeforeVisibility = reduced.Faces.Count;
            reduced = geometryBuffers.Replace(work => SurfaceVegetationVisibilityFilter.Filter(reduced, project, scene, maps,
                semantics, voxelSize, cancellation, work, progress.Report, compute, depthContext));
            rejectedAfterCompletion = facesBeforeVisibility - reduced.Faces.Count;
            context.ReportProgress(MeshStage.StageName, $"Rejected {rejectedAfterCompletion:N0} completed triangles contradicted by observed empty space.");
        }

        if (!completed)
        {
            reduced = TrimBoundary(reduced, geometryBuffers);
        }

        if (!completed && reduced.Faces.Count > faceLimit)
        {
            reduced = geometryBuffers.Replace(work => edgeCollapse.Reduce(reduced, faceLimit, cancellation, work: work, progress: progress.Report));
        }

        return new MeshCompletionResult(reduced, completed, rejectedBeforeCompletion, rejectedAfterCompletion, boundaryRemoved, completionTrimming);

        Surface TrimBoundary(Surface source, MeshGeometryBuffers buffers)
        {
            if (tiled || project.Settings.MeshBoundaryTrim == BoundaryTrimMode.Off)
            {
                return source;
            }

            var before = source.Faces.Count;
            context.ReportProgress(MeshStage.StageName, "Checking perimeter support across depth maps…");
            var result = buffers.Replace(work => SurfaceBoundaryTrimmer.Trim(source, depthContext,
                project.Settings, voxelSize, cancellation, work));
            boundaryRemoved = before - result.Faces.Count;
            context.ReportProgress(MeshStage.StageName, $"Boundary trim removed {boundaryRemoved:N0} of {before:N0} triangles before simplification.");
            return result;
        }
    }

    private void PrepareMeasurementHull(RunContext context, string directory, Surface surface, ObservedSurfaceIndex observed,
        CloudSemanticIndex? cloudLabels, double voxelSize, MeshProgress progress, Echo.Storage.Resources.WorkBuffers? work)
    {
        using var buffers = new MeshGeometryBuffers(work);
        var hull = buffers.Replace(output => detailRefitter.Refit(surface, observed, voxelSize * 6.5, context.Cancellation, output));
        hull = vegetation.SimplifyBeforeBudget(context, hull, buffers, cloudLabels, voxelSize, progress);
        hull = buffers.Replace(output => edgeCollapse.Reduce(hull, context.Run.Snapshot.Settings.FaceLimit, context.Cancellation,
            voxelSize * .15, work: output, progress: progress.Report));
        progress.Report(new OperationProgress("Save measurement hull", "Measuring and saving the separate measurement hull…"));
        writer.SaveMeasurementHull(context, directory, hull, work);
        context.Trace.EndOperation();
    }
}
