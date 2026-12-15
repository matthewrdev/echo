using Echo.Infrastructure;
using Echo.Meshing;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Tiling;
using Echo.Storage.Artifacts;
using Echo.Pipeline.Artifacts;

namespace Echo.Pipeline.Tiles;

public sealed class TileMeshProcessing : ITileMeshProcessing
{
    private readonly ITileBuilder builder;
    private readonly IMeshBuilder meshes;
    private readonly IFileOperations files;
    private readonly IJsonCodec json;
    private readonly ICheckpointPayloadCopier payloads;

    public TileMeshProcessing(ITileBuilder builder, IMeshBuilder meshes, IFileOperations files,
        IJsonCodec json, ICheckpointPayloadCopier payloads)
    {
        this.builder = builder;
        this.meshes = meshes;
        this.files = files;
        this.json = json;
        this.payloads = payloads;
    }

    public void Write(RunContext context, string directory, Surface surface, IReadOnlyList<DepthMap> maps,
        MeshDepthContext depthContext, Action<OperationProgress>? progress = null, string? preparedMesh = null)
    {
        var project = context.ProcessingProject;
        var report = progress ?? (update => context.ReportOperation("mesh", update));
        var settings = project.Settings;
        var scene = context.Scene();
        var semanticUnits = settings.OptimiseVegetation
            ? context.ReadArtifact<Dictionary<string, string>>("semantics", "units.json") : [];
        var sourceMaps = semanticUnits.ToDictionary(pair => pair.Key,
            pair => context.ReadData<SemanticMap>(context.Store.PathFor(pair.Value + "/semantics.json")));
        using var planes = new SemanticPlaneLease(sourceMaps, context.Work, context.Cancellation,
            vegetation: true, rock: true, includeSky: false);
        var semantics = planes.Maps;
        context.ReportProgress("mesh", "Building tile geometry and levels before UV generation…");
        if (surface.Faces.Count > settings.FaceLimit)
        {
            throw new EchoException($"The working mesh has {surface.Faces.Count:N0} triangles, exceeding its {settings.FaceLimit:N0} triangle budget. Increase that budget or reduce the reconstruction region.", 5);
        }

        var budgets = LodTriangleBudgets.Resolve(settings.LodDepth, settings.FaceLimit, settings.LodTriangleBudgets);
        var workGate = new object();
        var checkpoint = preparedMesh == null ? null
            : new TileMeshCheckpointSession(context, preparedMesh, directory, files, json, payloads, WriteTile);
        var root = builder.Build(surface, budgets,
            (id, geometry) => WriteTile(id, Path.Combine(directory, "tiles", id), geometry),
            context.Cancellation, context.Work, report, checkpoint, new TileBuildOptions
            {
                MaximumWorkers = Math.Max(1, context.Allocation?.AvailableWorkers ?? Echo.Resources.ResourceSizing.Processors()),
                MemoryBudgetBytes = context.Resources.MemoryBytes,
                Backend = settings.ComputeBackend,
                ConcurrentPersistence = true
            });
        files.AtomicJson(Path.Combine(directory, "tiles.json"), new TileManifest(1, project.Name, "Y", context.Run.Id, root));

        void WriteTile(string id, string folder, Surface geometry)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            context.ReportProgress("mesh", $"Assigning photographs and saving tile {id}…");
            Echo.Storage.Resources.WorkBuffers? tileWork;
            lock (workGate)
            {
                tileWork = context.Work?.CreateScope();
            }

            using var work = tileWork;
            var assigned = geometry.SourceImages.Count == geometry.Faces.Count ? geometry
                : meshes.AssignCameras(project, scene, maps, geometry, context.Cancellation,
                    retainUnobserved: true, work: work, depthContext: depthContext,
                    operationProgress: update => report(update with { Operation = $"Tile {id} · {update.Operation}" }));
            files.AtomicData(Path.Combine(folder, "mesh.json"), assigned, context.Cancellation);
            if (settings.OptimiseVegetation)
            {
                var labels = SurfaceVegetationClassifier.Classify(assigned, project, scene, maps, semantics,
                    context.Cancellation, work, update => report(update with { Operation = $"Tile {id} · {update.Operation}" }), depthContext: depthContext);
                var faces = SurfaceVegetationClassifier.FaceLabels(assigned, labels, context.Cancellation);
                files.AtomicWrite(Path.Combine(folder, "vegetation.bin"), stream => new FaceFlagsCodec().Write(stream, faces));
            }
        }
    }
}
