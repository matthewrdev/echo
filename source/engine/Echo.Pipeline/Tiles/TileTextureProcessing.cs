using Echo.Geometry;
using Echo.Storage.Artifacts;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Texturing;
using Echo.Texturing.Seams;
using Echo.Tiling;

namespace Echo.Pipeline.Tiles;

public sealed class TileTextureProcessing : ITileTextureProcessing
{
    private readonly IJsonCodec json;
    private readonly IFileOperations files;
    private readonly ITextureBaker baker;
    private readonly ITextureSeamLeveler seamLeveler;

    public TileTextureProcessing(IJsonCodec json, IFileOperations files, ITextureBaker baker, ITextureSeamLeveler seamLeveler)
    {
        this.json = json;
        this.files = files;
        this.baker = baker;
        this.seamLeveler = seamLeveler;
    }

    public void Execute(RunContext context)
    {
        var settings = context.Run.Snapshot.Settings;
        var meshPath = context.Artifact("mesh");
        var alignment = context.Artifact("alignment");
        settings.TexturePriority?.ValidateAlignment(alignment);
        var inputs = new Dictionary<string, object?>
        {
            ["tileTextureVersion"] = 1,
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
        var artifact = context.Build("texture", inputs, directory => Bake(context, meshPath, directory),
            sources: [meshPath, alignment]);
        context.Publish("texture", artifact);
    }

    private void Bake(RunContext context, string meshPath, string directory)
    {
        var meshDirectory = context.Store.PathFor(meshPath);
        var manifest = json.Read<TileManifest>(Path.Combine(meshDirectory, "tiles.json"));
        var scene = context.Scene();
        var project = json.Clone(context.Run.Snapshot);
        var surface = context.ReadData<Surface>(Path.Combine(meshDirectory, "mesh.json"));
        context.ReportProgress("texture", "Solving shared photographic colour corrections for the tile hierarchy…");
        var corrections = seamLeveler.Compute(context.Store, project, scene, surface, context.Cancellation, work: context.Work);
        // A source photograph receives the same exposure correction at every tile and level.
        var colours = TileColourCorrections.Average(surface, corrections.CornerOffsets, context.Cancellation);
        var root = BakeNode(context, project, scene, meshDirectory, directory, manifest.Root, 0, colours);
        files.AtomicJson(Path.Combine(directory, "tiles.json"), manifest with
        {
            Root = root
        });
    }

    private TileNode BakeNode(RunContext context, ProjectData project, ReconstructionScene scene, string meshDirectory,
        string directory, TileNode tile, int level, IReadOnlyDictionary<string, V3> colours)
    {
        context.Cancellation.ThrowIfCancellationRequested();
        context.ReportProgress("texture", $"Baking tile {tile.Id}…");
        var mesh = context.ReadData<Surface>(Path.Combine(meshDirectory, "tiles", tile.Id, "mesh.json"));
        var folder = tile.Id == "root" ? directory : Path.Combine(directory, "tiles", tile.Id);
        Directory.CreateDirectory(folder);
        project.Settings.TextureSize = Math.Min(context.Run.Snapshot.Settings.LodTextureSize, level == 0 ? 1024 : 4096);
        TileNode baked;
        using (var work = context.Work?.CreateScope())
        {
            var vegetation = project.Settings.OptimiseVegetation
                ? new FaceFlagsCodec().Read(Path.Combine(meshDirectory, "tiles", tile.Id, "vegetation.bin")) : null;
            var result = baker.Bake(context.Store, project, scene, mesh, Path.Combine(folder, "atlas.jpg"), context.Cancellation,
                progress: message => context.ReportProgress("texture", $"{tile.Id}: {message}"), work: work,
                vegetationFaces: vegetation,
                correctionForCorner: corner => colours.GetValueOrDefault(mesh.SourceImages[corner / 3]), writeAtlasVariants: false);
            if (tile.TriangleBudget is int budget && result.Surface!.Faces.Count > budget)
            {
                throw new EchoException($"Textured tile {tile.Id} exceeds its allocated triangle budget of {budget:N0}.", 5);
            }

            result.MeshFile = "mesh.json";
            result.UvsFile = "uvs.json";
            files.AtomicData(Path.Combine(folder, result.MeshFile), result.Surface!, context.Cancellation);
            files.AtomicData(Path.Combine(folder, result.UvsFile), new TextureCoordinates { Values = result.Uvs }, context.Cancellation);
            files.AtomicJson(Path.Combine(folder, "texture.json"), result);
            baked = tile with
            {
                Triangles = result.Surface!.Faces.Count,
                PhotographicTextureSize = result.Size
            };
        }

        var children = tile.Children.Select(child => BakeNode(context, project, scene, meshDirectory, directory,
            child, level + 1, colours)).ToArray();
        return baked with
        {
            Children = children
        };
    }
}
