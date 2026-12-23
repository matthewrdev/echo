using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Pipeline.Runs;
using Echo.Infrastructure;
using Echo.Meshing.Photographs;
using Echo.Meshing.Repair;
using Echo.Meshing.Topology;
using Echo.Meshing.Visibility;
using Echo.Pipeline.Exporting;

namespace Echo.Pipeline.Meshes;

internal sealed class MeshArtifactWriter
{
    private readonly IFileOperations fileOperations;
    private readonly IPlyWriter plyWriter;

    public MeshArtifactWriter(IFileOperations fileOperations,
        IPlyWriter plyWriter)
    {
        this.fileOperations = fileOperations;
        this.plyWriter = plyWriter;
    }

    public void SaveInferredSurface(MeshPreparation preparation, SurfaceHoleRepairResult repair)
    {
        if (repair.InferredSurface != null)
        {
            fileOperations.AtomicData(Path.Combine(preparation.Directory, "inferred-surface.json"), repair.InferredSurface, preparation.Context.Cancellation);
        }
    }

    public void SaveVegetation(string directory, bool[] faces)
    {
        fileOperations.AtomicWrite(Path.Combine(directory, "vegetation.bin"), stream => new FaceFlagsCodec().Write(stream, faces));
    }

    public void Save(MeshPreparation preparation, Surface mesh, MeshCompletionResult completion,
        MeshVegetationResult vegetation, SurfaceHoleRepairResult finalRepair, SurfaceIslandTrimResult trimming,
        SurfaceTopologyReport topology, PhotographCoverageReport photographCoverage, int extractedFaces,
        int reducedFaces, int excludedFaces, double detailTolerance)
    {
        var dir = preparation.Directory;
        var cancellation = preparation.Context.Cancellation;
        var project = preparation.Context.ProcessingProject;
        var completed = completion.Completed;
        var canopy = vegetation.Canopy;
        preparation.Progress.Report(new OperationProgress("Checkpoint prepared mesh", "Saving the prepared surface so LOD construction can resume…"));
        fileOperations.AtomicData(Path.Combine(dir, "mesh.json"), mesh, cancellation);
        plyWriter.Write(Path.Combine(dir, "mesh.ply"), mesh.Vertices, mesh.Faces);
        fileOperations.AtomicJson(Path.Combine(dir, "mesh.report.json"), new
        {
            boundaryRemovedFaces = completion.BoundaryRemovedFaces,
            vegetationRemovedFaces = vegetation.RemovedFaces,
            vegetationHoleRepair = vegetation.HoleRepair,
            vegetationCanopy = new
            {
                cellSize = vegetation.CellSize,
                removedFaces = canopy?.RemovedFaces ?? 0,
                mergedVertices = canopy?.MergedVertices ?? 0,
                rejectedCells = canopy?.RejectedCells ?? 0
            },
            excludedFaces,
            extractedFaces,
            reducedFaces,
            texturedFaces = mesh.Faces.Count,
            inferredColourFaces = photographCoverage.InferredFaces,
            photographCoverage,
            requestedFaceLimit = project.Settings.FaceLimit,
            faceLimitScope = "whole model",
            preparation.VoxelSize,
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
                rejectedBeforeCompletion = completion.RejectedBefore,
                rejectedAfterCompletion = completion.RejectedAfter
            },
            finalHoleRepair = finalRepair,
            completionDistance = completed ? preparation.VoxelSize * 24 : 0,
            islandTrimming = new
            {
                mode = project.Settings.MeshIslandMode,
                beforeEvidenceClipping = completion.Trimming != null,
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

    public void SaveMeasurementHull(RunContext context, string directory, Surface surface,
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
        context.ReportProgress(MeshStage.StageName, $"Saved a separate measurement hull with {hull.Faces.Count:N0} triangles and {topology.BoundaryEdges:N0} open edges.");
    }
}
