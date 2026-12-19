using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Compute;
using Echo.Meshing;
using Echo.Meshing.Repair;
using Echo.Meshing.Visibility;
using Echo.Simplification;
using Echo.DenseCloud;
using Echo.SceneSemantics;
using Echo.Storage.Artifacts;
using Echo.Pipeline.Semantics;

namespace Echo.Pipeline.Meshes;

internal sealed class MeshVegetationProcessing
{
    private readonly IEdgeCollapse edgeCollapse;
    private readonly ICloudStore clouds;
    private readonly ICloudSemanticGridStore cloudSemantics;
    private readonly IComputeService compute;

    public MeshVegetationProcessing(IEdgeCollapse edgeCollapse,
        ICloudStore clouds,
        ICloudSemanticGridStore cloudSemantics,
        IComputeService compute)
    {
        this.edgeCollapse = edgeCollapse;
        this.clouds = clouds;
        this.cloudSemantics = cloudSemantics;
        this.compute = compute;
    }

    public Surface SimplifyBeforeBudget(RunContext context, Surface surface, MeshGeometryBuffers buffers,
        CloudSemanticIndex? cloudLabels, double voxelSize, MeshProgress progress)
    {
        var project = context.ProcessingProject;
        if (cloudLabels == null)
        {
            return surface;
        }

        context.ReportProgress(MeshStage.StageName, "Flattening vegetation before allocating the shared triangle budget…");
        using var work = context.Work?.CreateScope();
        var labels = cloudLabels.Label(surface, context.Cancellation, work);
        var originalFaces = surface.Faces.Count;
        context.ReportProgress(MeshStage.StageName, $"Dense-cloud labels mark {labels.Count(value => value):N0}/{labels.Count:N0} vertices as vegetation before the face-budget cut.");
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
        context.ReportProgress(MeshStage.StageName, $"Vegetation flattening removed {originalFaces - surface.Faces.Count:N0} triangles before the shared budget was applied.");
        return surface;
    }

    /// <summary>
    /// Builds, or reuses, the dense cloud's semantic grid. Each cloud point takes the label of
    /// the pixel it was measured from, so the grid is built once per cloud and labelling later
    /// meshes is a lookup instead of a projection and occlusion pass through every photograph.
    /// </summary>
    public CloudSemanticIndex? LoadCloudSemantics(RunContext context, ReconstructionScene scene,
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
                context.ReportProgress(MeshStage.StageName, $"Labelling dense-cloud points from their source photographs · {streamed:N0}/{report.RetainedSamples:N0}",
                    (int)streamed, report.RetainedSamples, unit: "points");
            }, context.Cancellation);
            var grid = accumulator.Build();
            cloudSemantics.Write(Path.Combine(directory, "grid.bin"), grid, context.Cancellation);
            context.ReportProgress(MeshStage.StageName, $"Labelled {accumulator.LabelledPoints:N0} of {streamed:N0} dense-cloud points into {grid.Keys.Length:N0} semantic cells.");
        }, sources: [cloudPath, semanticsPath]);
        // Record the grid on the run so viewers can show the dense cloud's labels.
        context.Publish("cloud-semantics", artifact);
        var index = new CloudSemanticIndex(cloudSemantics.Read(context.Store.PathFor(artifact + "/grid.bin"), context.Cancellation));
        context.ReportProgress(MeshStage.StageName, $"Loaded {index.CellCount:N0} dense-cloud semantic cells for vegetation labelling.");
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

    public MeshVegetationResult Optimise(MeshPreparation preparation, Surface reduced)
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

        var vegetationRemovedFaces = 0;
        VegetationCanopyResult? canopy = null;
        var canopyCellSize = voxelSize * project.Settings.VegetationMeshToleranceMultiplier;
        var vegetationHoleRepair = new SurfaceHoleRepairResult(0, 0);
        if (project.Settings.OptimiseVegetation)
        {
            context.ReportProgress(MeshStage.StageName, "Allocating fewer triangles to vegetation confirmed by multiple visible photographs…");
            progress.Begin(MeshPhase.OptimiseVegetation);
            using var vegetationWork = preparedWork?.CreateScope();
            var labels = SurfaceVegetationClassifier.Classify(reduced, project, scene, maps, semantics, cancellation, vegetationWork, progress.Report, compute, depthContext,
                canopyDepthTolerance: voxelSize * 8);
            if (depthContext.InferredSurface != null)
            {
                labels = SurfaceInferredRegions.PreserveGeometry(reduced, labels, depthContext.InferredSurface,
                    depthContext.InferredTolerance, cancellation, vegetationWork);
            }

            context.ReportProgress(MeshStage.StageName, "Filling bounded vegetation gaps confirmed by visible photographs…");
            vegetationHoleRepair = SurfaceVegetationHoleRepair.Fill(reduced, labels, project, scene, maps, semantics,
                voxelSize, cancellation, vegetationWork, progress.Report, depthContext);
            context.ReportProgress(MeshStage.StageName, $"Closed {vegetationHoleRepair.RepairedHoles:N0} vegetation holes with {vegetationHoleRepair.AddedFaces:N0} inferred triangles.");
            var before = reduced.Faces.Count;
            canopyCellSize = VegetationCanopyScale.Resolve(reduced, labels, voxelSize,
                project.Settings.VegetationMeshToleranceMultiplier, cancellation, faceLimit);
            context.ReportProgress(MeshStage.StageName, $"Approximating vegetation canopy on a {canopyCellSize:F3}-unit grid…");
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
            context.ReportProgress(MeshStage.StageName, $"Removed {vegetationRemovedFaces:N0} vegetation triangles; rock and material boundaries remain fixed.");
        }

        return new MeshVegetationResult(reduced, vegetationRemovedFaces, vegetationHoleRepair, canopyCellSize, canopy);
    }
}
