using Echo.Imaging;
using Echo.Geometry;
using Echo.Models;
using Echo.Projects;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;
using Echo.Texturing.Layout;
using Echo.Texturing.Rasterization;
using Echo.Texturing.Seams;
using Echo.Texturing.Reuse;
using SkiaSharp;

namespace Echo.Texturing;

public sealed class TextureBaker : ITextureBaker
{
    private readonly ITextureLayoutPlanner layoutPlanner;
    private readonly ITextureRasterizer rasterizer;
    private readonly IRasterImageService images;
    private readonly ITextureSeamLeveler seamLeveler;
    private readonly ITextureIslandReuser islandReuser;

    public TextureBaker(ITextureLayoutPlanner layoutPlanner, ITextureRasterizer rasterizer,
        IRasterImageService images, ITextureSeamLeveler seamLeveler, ITextureIslandReuser islandReuser)
    {
        this.layoutPlanner = layoutPlanner;
        this.rasterizer = rasterizer;
        this.images = images;
        this.seamLeveler = seamLeveler;
        this.islandReuser = islandReuser;
    }

    /// <summary>Builds or reuses UV layout, applies photographic corrections and writes atlas output with a textured mesh.</summary>
    public TextureResult Bake(IProjectPaths store, ProjectData project, ReconstructionScene scene, Surface mesh,
        string output, CancellationToken cancellation, Action<string>? progress = null,
        IReadOnlyList<bool>? vegetationFaces = null, Action<OperationProgress>? operationProgress = null,
        WorkBuffers? work = null, TextureLayout? preparedLayout = null, Func<int, V3>? correctionForCorner = null,
        bool writeAtlasVariants = true, IReadOnlyDictionary<string, SemanticMap>? semantics = null)
    {
        var classifyVegetation = preparedLayout == null && vegetationFaces == null
            && project.Settings.OptimiseVegetation && project.Settings.VegetationTextureScale < 1;
        if (classifyVegetation && semantics != null)
        {
            vegetationFaces = TextureVegetationClassifier.Classify(project, scene, mesh, semantics, cancellation);
        }

        var layout = preparedLayout ?? layoutPlanner.Plan(project, scene, mesh, cancellation, progress, vegetationFaces, work, operationProgress);
        var surface = work?.Surface() ?? new Surface();
        var result = CreateTextureResult(project.Settings, layout, surface, work);
        var patches = layout.Patches;
        var cornerOffsets = BuildTexturedMesh(mesh, surface, layout, result, correctionForCorner, cancellation, operationProgress);

        var cacheBytes = Math.Min(64L * 1024 * 1024, work?.AvailableMemoryBytes / 16 ?? 64L * 1024 * 1024);
        using var cacheReservation = work?.TryReserveMemory(cacheBytes);
        using var photographs = new TexturePhotographCache(work != null && cacheReservation == null ? 0 : cacheBytes);
        progress?.Invoke("Levelling exposure and colour differences along photographic seams…");
        result.Corrections = cornerOffsets == null
            ? seamLeveler.Compute(store, project, scene, surface, cancellation, operationProgress, work, semantics, photographs)
            : new TextureSeamCorrections { CornerOffsets = cornerOffsets };
        result.SeamEdges = result.Corrections.SeamEdges;
        result.MeanSeamDifferenceBefore = result.Corrections.MeanDifferenceBefore;
        result.MeanSeamDifferenceAfter = result.Corrections.MeanDifferenceAfter;

        progress?.Invoke("Baking source photographs into the packed mesh UVs…");
        using var atlas = new SKBitmap(result.Size, result.Size);
        result.CoverageFraction = rasterizer.Paint(store, project, scene, surface, result, patches, atlas, cancellation, operationProgress, work, semantics, photographs);
        if (project.Settings.TextureReuseIslands)
        {
            operationProgress?.Invoke(new OperationProgress("Island reuse", "Comparing texture island colours and patterns…"));
            if (islandReuser.Apply(project.Settings, layout, result, atlas, cancellation, progress))
            {
                result.CoverageFraction = rasterizer.Paint(store, project, scene, surface, result, patches, atlas, cancellation, operationProgress, work, semantics, photographs);
            }
        }

        FinishAtlasColours(atlas, project.Settings, result, cancellation, progress, operationProgress);
        SaveAtlas(atlas, result, output, project.Settings.TextureJpegQuality, writeAtlasVariants,
            cancellation, progress, operationProgress);

        return result;
    }

    private TextureResult CreateTextureResult(Settings settings, TextureLayout layout, Surface surface, WorkBuffers? work)
    {
        var patches = layout.Patches;
        var vegetationCharts = layout.VegetationChartCount;
        var size = settings.TextureSize;
        var scale = layout.TexelsPerWorldUnit;

        return new TextureResult
        {
            Uvs = work?.List(new UvRecordCodec()) ?? [],
            Size = size,
            MinimumAtlasSize = layout.MinimumAtlasSize,
            GutterPixels = layout.GutterPixels,
            Surface = surface,
            MeshFile = "mesh.json",
            ChartCount = patches.Count,
            VegetationChartCount = vegetationCharts,
            VegetationTextureScale = vegetationCharts == 0 ? 1 : settings.VegetationTextureScale,
            TexelsPerWorldUnit = scale,
            BaselineTexelsPerWorldUnit = layout.BaselineTexelsPerWorldUnit
        };
    }

    private V3[]? BuildTexturedMesh(Surface mesh, Surface surface, TextureLayout layout, TextureResult result,
        Func<int, V3>? correctionForCorner, CancellationToken cancellation, Action<OperationProgress>? operationProgress)
    {
        var patches = layout.Patches;
        var size = result.Size;
        var scale = layout.TexelsPerWorldUnit;

        operationProgress?.Invoke(new OperationProgress("UV mesh", "Building the textured mesh and UV coordinates…", 0, patches.Count, "charts"));
        var completedCharts = 0;
        var cornerOffsets = correctionForCorner == null ? null : new V3[mesh.Faces.Count * 3];

        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            var lookup = new Dictionary<int, int>();
            foreach (var vertex in patch.Coordinates)
            {
                lookup.Add(vertex.Key, surface.Vertices.Count);
                surface.Vertices.Add(mesh.Vertices[patch.SourceVertex(vertex.Key)]);
                var point = patch.Coordinate(vertex.Key, patch.QuarterTurns);
                result.Uvs.Add([(patch.AtlasBounds.Left + point.X * scale) / size,
                    (patch.AtlasBounds.Top + point.Y * scale) / size]);
            }

            for (var chartFace = 0; chartFace < patch.Faces.Count; chartFace++)
            {
                var index = patch.Faces[chartFace];
                var face = patch.Triangles[chartFace];
                if (cornerOffsets != null && correctionForCorner != null)
                {
                    var outputCorner = surface.Faces.Count * 3;
                    for (var corner = 0; corner < 3; corner++)
                    {
                        cornerOffsets[outputCorner + corner] = correctionForCorner(index * 3 + corner);
                    }
                }

                surface.Faces.Add([lookup[face[0]], lookup[face[1]], lookup[face[2]]]);
                surface.SourceImages.Add(mesh.SourceImages[index]);
            }

            completedCharts++;
            if (completedCharts % 1000 == 0 || completedCharts == patches.Count)
            {
                operationProgress?.Invoke(new OperationProgress("UV mesh", "Building the textured mesh and UV coordinates…", completedCharts, patches.Count, "charts"));
            }
        }

        return cornerOffsets;
    }

    private void FinishAtlasColours(SKBitmap atlas, Settings settings, TextureResult result,
        CancellationToken cancellation, Action<string>? progress, Action<OperationProgress>? operationProgress)
    {
        if (settings.TextureColourEnhancement > 0)
        {
            operationProgress?.Invoke(new OperationProgress("Colour enhancement", "Finishing texture contrast and colour…"));
            progress?.Invoke("Finishing texture contrast and colour…");
            TextureColourEnhancer.Apply(atlas, settings.TextureColourEnhancement, cancellation);
        }

        if (settings.ColourGrade is { IsIdentity: false } grade)
        {
            operationProgress?.Invoke(new OperationProgress("Colour grading", "Applying saved colour grade…"));
            progress?.Invoke("Applying saved colour grade…");
            new ColourGradeTransform(grade).Apply(atlas, cancellation);
            result.ColourGrade = grade;
        }
    }

    private void SaveAtlas(SKBitmap atlas, TextureResult result, string output, int quality, bool writeAtlasVariants,
        CancellationToken cancellation, Action<string>? progress, Action<OperationProgress>? operationProgress)
    {
        operationProgress?.Invoke(new OperationProgress("Atlas encoding", "Encoding the photographic texture atlas…", 0, 1, "atlases"));
        progress?.Invoke("Encoding the photographic texture atlas…");
        images.Save(atlas, output, SKEncodedImageFormat.Jpeg, quality);
        operationProgress?.Invoke(new OperationProgress("Atlas encoding", "Photographic atlas encoded.", 1, 1, "atlases"));
        if (writeAtlasVariants)
        {
            SaveVariants(atlas, result, output, quality, cancellation, progress, operationProgress);
        }
    }

    private void SaveVariants(SKBitmap atlas, TextureResult result, string output, int quality,
        CancellationToken cancellation, Action<string>? progress, Action<OperationProgress>? operationProgress)
    {
        string[] steps = ["Filter atlas", "Encode variant"];
        operationProgress?.Invoke(new OperationProgress("Atlas variants", "Preparing smaller atlases…") { Steps = steps, StepIndex = 0 });
        var tables = new TextureTransferTables();
        SKBitmap? previous = null;
        try
        {
            for (var size = result.Size / 2; size >= result.MinimumAtlasSize; size /= 2)
            {
                cancellation.ThrowIfCancellationRequested();
                progress?.Invoke($"Filtering {size:N0} × {size:N0} atlas with shared UVs…");
                operationProgress?.Invoke(new OperationProgress("Atlas variants", $"Filtering {size:N0} × {size:N0} atlas…") { Steps = steps, StepIndex = 0 });
                var reduced = TextureAtlasDownsampler.Half(previous ?? atlas, cancellation, tables);
                previous?.Dispose();
                previous = reduced;

                var filename = Path.GetFileNameWithoutExtension(output) + $"-{size}.jpg";
                operationProgress?.Invoke(new OperationProgress("Atlas variants", $"Encoding {size:N0} × {size:N0} atlas…") { Steps = steps, StepIndex = 1 });
                images.Save(reduced, Path.Combine(Path.GetDirectoryName(output) ?? ".", filename), SKEncodedImageFormat.Jpeg, quality);
                result.Variants.Add(new TextureAtlasVariant
                {
                    Size = size,
                    GutterPixels = result.GutterPixels * size / result.Size,
                    File = filename
                });
            }
        }
        finally
        {
            previous?.Dispose();
        }
    }
}
