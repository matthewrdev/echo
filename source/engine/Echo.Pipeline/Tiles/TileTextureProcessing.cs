using System.Collections.Concurrent;
using Echo.Geometry;
using Echo.Pipeline.Texture;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Texturing;
using Echo.Texturing.Seams;
using Echo.Tiling;
using Echo.Pipeline.Artifacts;

namespace Echo.Pipeline.Tiles;

public sealed class TileTextureProcessing : ITileTextureProcessing
{
    private readonly IJsonCodec json;
    private readonly IFileOperations files;
    private readonly ITextureBaker baker;
    private readonly ITextureSeamLeveler seamLeveler;
    private readonly ICheckpointPayloadCopier payloads;
    private readonly ITextureSemanticSource semantics;

    public TileTextureProcessing(IJsonCodec json, IFileOperations files, ITextureBaker baker, ITextureSeamLeveler seamLeveler,
        ICheckpointPayloadCopier payloads, ITextureSemanticSource semantics)
    {
        this.json = json;
        this.files = files;
        this.baker = baker;
        this.seamLeveler = seamLeveler;
        this.payloads = payloads;
        this.semantics = semantics;
    }

    public void Execute(RunContext context)
    {
        var settings = context.Run.Snapshot.Settings;
        var meshPath = context.Artifact("mesh");
        var alignment = context.Artifact("alignment");
        var needsSemantics = settings.TextureSuppressSky || settings.OptimiseVegetation;
        var semanticPath = needsSemantics ? context.Run.Artifacts.GetValueOrDefault("semantics") : null;
        settings.TexturePriority?.ValidateAlignment(alignment);
        settings.TextureRestoration?.ValidateAlignment(alignment);
        var inputs = new Dictionary<string, object?>
        {
            ["tileTextureVersion"] = settings.TextureSuppressSky && semanticPath != null ? 5 : 4,
            ["vegetationClassificationVersion"] = 1,
            ["vegetationBudgetVersion"] = 2,
            ["chartLabelSmoothingVersion"] = 1,
            ["chartBoundarySmoothingVersion"] = 1,
            ["sharedVegetationVersion"] = 2,
            ["optimiseVegetation"] = settings.OptimiseVegetation,
            ["skySemantics"] = semanticPath,
            ["texturePackingDivisor"] = settings.TexturePackingDivisor,
            ["textureReuseIslands"] = settings.TextureReuseIslands,
            ["textureReuseColourTolerance"] = settings.TextureReuseColourTolerance,
            ["textureReuseVariationTolerance"] = settings.TextureReuseVariationTolerance,
            ["meshPath"] = meshPath,
            ["alignment"] = alignment,
            ["lodTextureSize"] = settings.LodTextureSize,
            ["texturePriority"] = settings.TexturePriority,
            ["vegetationTextureScale"] = settings.VegetationTextureScale,
            ["colourGrade"] = settings.ColourGrade,
            ["textureSuppressSky"] = settings.TextureSuppressSky,
            ["textureSkyMarginPixels"] = settings.TextureSkyMarginPixels,
            ["textureChartFaces"] = settings.TextureChartFaces,
            ["textureChartAngle"] = settings.TextureChartAngle,
            ["textureGutter"] = settings.TextureGutter,
            ["textureJpegQuality"] = settings.TextureJpegQuality,
            ["textureSeamBlendPixels"] = settings.TextureSeamBlendPixels,
            ["textureColourEnhancement"] = settings.TextureColourEnhancement,
            ["computeBackend"] = settings.ComputeBackend,
            ["computeImplementation"] = context.ComputeImplementation(Echo.Compute.ComputeOperation.Texture)
        };
        TextureJointSolveFingerprint.AddInputs(inputs, settings.TextureJointSolve);
        if (settings.TextureRestoration is { Strokes.Count: > 0 } || settings.TextureCorrectLensFlare)
        {
            inputs["photoRestorationVersion"] = 1;
            inputs["textureRestoration"] = settings.TextureRestoration;
            inputs["textureCorrectLensFlare"] = settings.TextureCorrectLensFlare;
        }

        var artifact = context.Build("texture", inputs, directory => Bake(context, meshPath, directory, inputs),
            algorithmVersion: TextureJointSolveFingerprint.TextureVersion(settings.TextureJointSolve),
            sources: semanticPath == null ? [meshPath, alignment] : [meshPath, alignment, semanticPath]);
        context.Publish("texture", artifact);
    }

    private void Bake(RunContext context, string meshPath, string directory, object inputs)
    {
        var meshDirectory = context.Store.PathFor(meshPath);
        var manifest = json.Read<TileManifest>(Path.Combine(meshDirectory, "tiles.json"));
        var scene = context.Scene();
        var project = json.Clone(context.ProcessingProject);
        var surface = context.ReadData<Surface>(Path.Combine(meshDirectory, "mesh.json"));
        var progress = new TileTextureProgress(manifest.Root, project.Settings, update => context.ReportOperation("texture", update));
        progress.Shared(new OperationProgress("Shared exposure", "Solving photographic colour corrections for the hierarchy…"));
        using var planes = new SemanticPlaneLease(semantics.Read(context), context.Work, context.Cancellation,
            includeSky: project.Settings.TextureSuppressSky);
        var semanticMaps = planes.Maps;
        var corrections = seamLeveler.Compute(context.Store, project, scene, surface, context.Cancellation, progress.Shared, work: context.Work, semantics: semanticMaps);
        // A source photograph receives the same exposure correction at every tile and level.
        var colours = TileColourCorrections.Average(surface, corrections.CornerOffsets, context.Cancellation);
        var jobs = new List<TileTextureJob>();
        Schedule(manifest.Root, 0);
        var saved = new ConcurrentDictionary<string, TileNode>(StringComparer.Ordinal);
        var workGate = new object();
        var maximumPhoto = project.Images.Select(photo => (long)photo.Width * photo.Height).DefaultIfEmpty(0).Max();
        var atlasSize = Math.Min(project.Settings.LodTextureSize, 4096);
        var largestTile = jobs.Max(job => (long)job.Tile.Triangles);
        var workerBytes = 256L * 1024 * 1024 + (long)atlasSize * atlasSize * 32 + maximumPhoto * 8 + largestTile * 512;
        using var admission = context.Allocation?.Schedule("Texture tiles", jobs.Count, workerBytes, jobs.Count, context.Cancellation);
        var workers = admission?.Allocation.Workers ?? Echo.Resources.ResourceSizing.Workers(jobs.Count,
            bytesPerWorker: workerBytes, availableBytes: context.WorkingMemoryBytes);
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = context.Cancellation }, job =>
        {
            var workerProject = json.Clone(project);
            var result = BakeNode(context, workerProject, scene, meshDirectory, directory, job.Tile, job.Level,
                colours, inputs, progress, semanticMaps, workGate);
            saved[job.Tile.Id] = result;
        });
        var root = RestoreHierarchy(manifest.Root);

        void Schedule(TileNode tile, int level)
        {
            jobs.Add(new TileTextureJob(tile, level));
            foreach (var child in tile.Children)
            {
                Schedule(child, level + 1);
            }
        }

        TileNode RestoreHierarchy(TileNode tile) => saved[tile.Id] with
        {
            Children = tile.Children.Select(RestoreHierarchy).ToArray()
        };
        progress.SaveHierarchy();
        files.AtomicJson(Path.Combine(directory, "tiles.json"), manifest with
        {
            Root = root
        });
    }

    private TileNode BakeNode(RunContext context, ProjectData project, ReconstructionScene scene, string meshDirectory,
        string directory, TileNode tile, int level, IReadOnlyDictionary<string, V3> colours, object inputs, TileTextureProgress progress, IReadOnlyDictionary<string, SemanticMap> semanticMaps, object workGate)
    {
        context.Cancellation.ThrowIfCancellationRequested();
        var tileProgress = progress.Begin(tile, level);
        var operation = "Load inputs";
        void Report(OperationProgress update)
        {
            operation = update.Operation;
            tileProgress.Report(update);
        }

        var tileInputs = new Dictionary<string, object?>
        {
            ["inputs"] = inputs,
            ["id"] = tile.Id,
            ["level"] = level
        };
        var artifact = context.Build("texture-tile", tileInputs, folder =>
        {
            var mesh = context.ReadData<Surface>(Path.Combine(meshDirectory, "tiles", tile.Id, "mesh.json"));
            project.Settings.TextureSize = Math.Min(context.Run.Snapshot.Settings.LodTextureSize, level == 0 ? 1024 : 4096);
            Echo.Storage.Resources.WorkBuffers? tileWork;
            lock (workGate)
            {
                tileWork = context.Work?.CreateScope();
            }

            using var work = tileWork;
            var result = baker.Bake(context.Store, project, scene, mesh, Path.Combine(folder, "atlas.jpg"), context.Cancellation,
                progress: message => Report(new OperationProgress(operation, message)), operationProgress: Report, work: work,
                correctionForCorner: corner => colours.GetValueOrDefault(mesh.SourceImages[corner / 3]), writeAtlasVariants: false, semantics: semanticMaps);
            if (tile.TriangleBudget is int budget && result.Surface!.Faces.Count > budget)
            {
                context.ReportProgress("texture", $"LOD budget warning: keeping textured tile {tile.Id} with {result.Surface.Faces.Count:N0} triangles; target {budget:N0}. Output will still be saved.");
            }

            result.MeshFile = "mesh.json";
            result.UvsFile = "uvs.json";
            Report(new OperationProgress("Save texture", "Saving textured geometry…", 0, 3, "files"));
            files.AtomicData(Path.Combine(folder, result.MeshFile), result.Surface!, context.Cancellation);
            Report(new OperationProgress("Save texture", "Saving UV coordinates…", 1, 3, "files"));
            files.AtomicData(Path.Combine(folder, result.UvsFile), new TextureCoordinates { Values = result.Uvs }, context.Cancellation);
            Report(new OperationProgress("Save texture", "Saving texture metadata…", 2, 3, "files"));
            files.AtomicJson(Path.Combine(folder, "texture.json"), result);
            var baked = tile with
            {
                Triangles = result.Surface!.Faces.Count,
                PhotographicTextureSize = result.Size
            };
            files.AtomicJson(Path.Combine(folder, "tile.texture.json"), baked);
        }, algorithmVersion: TextureJointSolveFingerprint.TileVersion(project.Settings.TextureJointSolve), sources: [context.Artifact("mesh"), context.Artifact("alignment")]);
        var path = context.Store.PathFor(artifact);
        var destination = tile.Id == "root" ? directory : Path.Combine(directory, "tiles", tile.Id);
        payloads.Copy(path, destination, context.Cancellation);
        var saved = json.Read<TileNode>(Path.Combine(path, "tile.texture.json"));
        progress.Saved();

        return saved;
    }
}
