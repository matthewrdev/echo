using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Compute;
using Echo.Meshing.Visibility;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.Tiles;

namespace Echo.Pipeline.Meshes;

internal sealed class MeshStage : IPipelineStage
{
    private readonly IMeshSurfacePreparation surfaces;
    private readonly ITileMeshProcessing tiles;
    private readonly ICheckpointPayloadCopier payloads;
    private readonly IMeshPhotographRefiner photographs;

    public MeshStage(IMeshSurfacePreparation surfaces,
        ITileMeshProcessing tiles,
        ICheckpointPayloadCopier payloads,
        IMeshPhotographRefiner photographs)
    {
        this.surfaces = surfaces;
        this.tiles = tiles;
        this.payloads = payloads;
        this.photographs = photographs;
    }

    internal const string StageName = "mesh";
    public string Name => StageName;
    public int Order => 6;

    public void Execute(RunContext context)
    {
        var project = context.ProcessingProject;
        var store = context.Store;
        var cancellation = context.Cancellation;
        var alignment = context.Artifact("alignment");
        var depthUnits = context.DepthUnits();
        var fusionPath = context.Artifact("fusion");
        var semanticsPath = project.Settings.OptimiseVegetation ? context.Artifact("semantics") : null;
        var meshInputs = new Dictionary<string, object?>
        {
            ["fusionPath"] = fusionPath,
            ["depthUnits"] = depthUnits,
            ["alignment"] = alignment,
            ["completionVersion"] = (project.Settings.MeshCompleteSurface ? 29 : 11)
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
        if (!tiled && project.Settings.MeshBoundaryTrim != BoundaryTrimMode.Off)
        {
            meshInputs["boundaryTrim"] = project.Settings.MeshBoundaryTrim;
            meshInputs["boundaryTrimVersion"] = project.Settings.MeshBoundaryTrim.UsesSubjectField() ? 6 : 2;
        }

        var faceLimit = project.Settings.FaceLimit;
        var preparation = new Dictionary<string, object?>(meshInputs);
        if (tiled)
        {
            preparation["processingKind"] = ProcessingKind.Lod;
            meshInputs["processingKind"] = ProcessingKind.Lod;
            meshInputs["tileGeometryVersion"] = 4;
            meshInputs["lodTriangleBudgets"] = LodTriangleBudgets.Resolve(project.Settings.LodDepth, faceLimit, project.Settings.LodTriangleBudgets);
            meshInputs["lodDepth"] = project.Settings.LodDepth;
        }

        meshInputs["photographRefinementVersion"] = 1;

        var meshVersion = project.Settings.MeshCompleteSurface
            ? "echo-0.1.0-surface30-adaptive-poisson"
            : "echo-0.1.0-surface30-adaptive";
        if (project.Settings.MeshCompleteSurface && project.Settings.MeshCloseInteriorHoles)
        {
            meshVersion = "echo-0.1.0-surface32-opening-footprint";
        }

        var meshPath = context.Build("mesh", GpsCropFingerprint.Apply(meshInputs, project.Settings.GpsPolygons), dir =>
        {
            var inputs = new MeshStageInputs(context, depthUnits);
            var progress = new MeshProgress(project.Settings, update => context.ReportOperation(Name, update));
            var prepared = context.Build(tiled ? "mesh-prepared" : "mesh",
                GpsCropFingerprint.Apply(preparation, project.Settings.GpsPolygons),
                folder => surfaces.Prepare(context, inputs, folder, progress), algorithmVersion: meshVersion,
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
            var focus = photographs.Measure(context, inputs.Scene, progress.Report);
            using var depth = new MeshDepthContext(project, inputs.Scene, inputs.Maps, context.Work, cancellation)
            {
                Sharpness = focus
            };
            photographs.Refine(context, inputs, depth, preparedDirectory, dir, progress.Report);
            if (tiled)
            {
                // Refinement's scratch scope is released before the tiles open the new mesh.
                var mesh = context.ReadData<Surface>(Path.Combine(dir, "mesh.json"));
                progress.Begin(MeshPhase.BuildLodTiles);
                tiles.Write(context, dir, mesh, inputs, depth, progress.Report, prepared);
            }

            progress.Begin(MeshPhase.SaveMesh);
        }, algorithmVersion: meshVersion, sources: [fusionPath, .. depthUnits, alignment, semanticsPath]);
        context.Publish("mesh", meshPath);
    }
}
