using Echo.Infrastructure;
using Echo.Meshing;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Tiling;
using Echo.Storage.Artifacts;

namespace Echo.Pipeline.Tiles;

public sealed class TileMeshProcessing : ITileMeshProcessing
{
    private readonly ITileBuilder builder;
    private readonly IMeshBuilder meshes;
    private readonly IFileOperations files;

    public TileMeshProcessing(ITileBuilder builder, IMeshBuilder meshes, IFileOperations files)
    {
        this.builder = builder;
        this.meshes = meshes;
        this.files = files;
    }

    public void Write(RunContext context, string directory, Surface surface, IReadOnlyList<DepthMap> maps,
        MeshDepthContext depthContext)
    {
        var project = context.Run.Snapshot;
        var settings = project.Settings;
        var scene = context.Scene();
        var semanticUnits = settings.OptimiseVegetation
            ? context.ReadArtifact<Dictionary<string, string>>("semantics", "units.json") : [];
        var semantics = semanticUnits.ToDictionary(pair => pair.Key,
            pair => context.ReadData<SemanticMap>(context.Store.PathFor(pair.Value + "/semantics.json")));
        context.ReportProgress("mesh", "Building tile geometry and levels before UV generation…");
        if (surface.Faces.Count > settings.FaceLimit)
        {
            throw new EchoException($"The working mesh has {surface.Faces.Count:N0} triangles, exceeding its {settings.FaceLimit:N0} triangle budget. Increase that budget or reduce the reconstruction region.", 5);
        }

        var budgets = LodTriangleBudgets.Resolve(settings.LodDepth, settings.FaceLimit, settings.LodTriangleBudgets);
        var root = builder.Build(surface, budgets, (id, geometry) =>
        {
            context.Cancellation.ThrowIfCancellationRequested();
            context.ReportProgress("mesh", $"Assigning photographs and saving tile {id}…");
            using var work = context.Work?.CreateScope();
            var assigned = geometry.SourceImages.Count == geometry.Faces.Count ? geometry
                : meshes.AssignCameras(project, scene, maps, geometry, context.Cancellation,
                    retainUnobserved: true, work: work, depthContext: depthContext);
            var folder = Path.Combine(directory, "tiles", id);
            files.AtomicData(Path.Combine(folder, "mesh.json"), assigned, context.Cancellation);
            if (settings.OptimiseVegetation)
            {
                var labels = SurfaceVegetationClassifier.Classify(assigned, project, scene, maps, semantics,
                    context.Cancellation, work, depthContext: depthContext);
                var faces = SurfaceVegetationClassifier.FaceLabels(assigned, labels, context.Cancellation);
                files.AtomicWrite(Path.Combine(folder, "vegetation.bin"), stream => new FaceFlagsCodec().Write(stream, faces));
            }
        }, context.Cancellation, context.Work);
        files.AtomicJson(Path.Combine(directory, "tiles.json"), new TileManifest(1, project.Name, "Y", context.Run.Id, root));
    }
}
