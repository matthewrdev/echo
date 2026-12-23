using Echo.Compute;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Pipeline.Tiles;
using Echo.Texturing.Layout;
using Echo.Texturing.Seams;
using Echo.Texturing;

namespace Echo.Pipeline.Texture;

/// <summary>Reuses or builds UV layouts and coordinates photographic atlas baking for models or tiles.</summary>
public sealed class TextureStage : IPipelineStage
{
    private const int AdaptiveChartVersion = 3;
    private readonly IFileOperations fileOperations;
    private readonly IJsonCodec jsonCodec;
    private readonly ITextureBaker textureBaker;
    private readonly ITileTextureProcessing tiles;
    private readonly ITextureLayoutPlanner layoutPlanner;
    private readonly ITextureLayoutStore layouts;
    private readonly ITextureSemanticSource semantics;
    private readonly ITexturePlacementAccelerator[] packingAccelerators;

    public TextureStage(IFileOperations fileOperations, IJsonCodec jsonCodec, ITextureBaker textureBaker,
        ITextureLayoutPlanner layoutPlanner, ITextureLayoutStore layouts, IEnumerable<ITexturePlacementAccelerator> packingAccelerators, ITileTextureProcessing tiles, ITextureSemanticSource semantics)
    {
        this.fileOperations = fileOperations;
        this.jsonCodec = jsonCodec;
        this.textureBaker = textureBaker;
        this.tiles = tiles;
        this.layoutPlanner = layoutPlanner;
        this.layouts = layouts;
        this.semantics = semantics;
        this.packingAccelerators = packingAccelerators.ToArray();
    }

    public string Name => "texture";
    public int Order => 7;

    public void Execute(RunContext context)
    {
        if (context.Run.Snapshot.Settings.ProcessingKind == ProcessingKind.Lod)
        {
            tiles.Execute(context);
            return;
        }

        var project = context.ProcessingProject;
        var store = context.Store;
        var cancellation = context.Cancellation;
        var progress = new TextureProgress(project.Settings, update => context.ReportOperation(Name, update));
        progress.Report(new OperationProgress("Load inputs", "Loading texture inputs…") { Steps = [] });
        var alignment = context.Artifact("alignment");
        project.Settings.TexturePriority?.ValidateAlignment(alignment);
        project.Settings.TextureRestoration?.ValidateAlignment(alignment);
        var scene = context.Scene();
        var meshPath = context.Artifact("mesh");
        var needsSemantics = project.Settings.TextureSuppressSky || project.Settings.OptimiseVegetation;
        var semanticPath = needsSemantics ? context.Run.Artifacts.GetValueOrDefault("semantics") : null;
        var inputs = new Dictionary<string, object?>
        {
            ["meshPath"] = meshPath,
            ["alignment"] = alignment,
            ["textureSize"] = project.Settings.TextureSize,
            ["textureVersion"] = project.Settings.TextureSuppressSky && semanticPath != null ? 30 : 29,
            ["vegetationClassificationVersion"] = 1,
            ["vegetationBudgetVersion"] = 2,
            ["chartLabelSmoothingVersion"] = 1,
            ["chartBoundarySmoothingVersion"] = 1,
            ["sharedVegetationVersion"] = 2,
            ["optimiseVegetation"] = project.Settings.OptimiseVegetation,
            ["skySemantics"] = semanticPath,
            ["texturePackingDivisor"] = project.Settings.TexturePackingDivisor,
            ["textureReuseIslands"] = project.Settings.TextureReuseIslands,
            ["textureReuseColourTolerance"] = project.Settings.TextureReuseColourTolerance,
            ["textureReuseVariationTolerance"] = project.Settings.TextureReuseVariationTolerance,
            ["texturePriority"] = project.Settings.TexturePriority,
            ["computeBackend"] = project.Settings.ComputeBackend,
            ["computeImplementation"] = context.ComputeImplementation(ComputeOperation.Texture),
            ["packingImplementation"] = project.Settings.ComputeBackend == ComputeBackend.Cpu ? "cpu" : string.Join(";", packingAccelerators.Select(accelerator => accelerator.Implementation)),
            ["vegetationTextureScale"] = project.Settings.VegetationTextureScale,
            ["textureJpegQuality"] = project.Settings.TextureJpegQuality,
            ["textureChartFaces"] = project.Settings.TextureChartFaces,
            ["textureChartAngle"] = project.Settings.TextureChartAngle,
            ["textureGutter"] = project.Settings.TextureGutter,
            ["textureSuppressSky"] = project.Settings.TextureSuppressSky,
            ["textureSkyMarginPixels"] = project.Settings.TextureSkyMarginPixels
        };
        var subject = project.Settings.MeshBoundaryTrim.UsesSubjectField() && project.Settings.ProcessingKind == ProcessingKind.Model;
        if (SeamRegistrationPolicy.Enabled(project.Settings, context.Work))
        {
            inputs["seamRegistrationVersion"] = subject ? 2 : 1;
        }

        var adaptive = AdaptiveTexturePolicy.Enabled(project, context.Work);
        if (adaptive)
        {
            inputs["adaptiveChartVersion"] = subject ? 5 : AdaptiveChartVersion;
        }

        TextureJointSolveFingerprint.AddInputs(inputs, project.Settings.TextureJointSolve);
        // Preserve the existing photographic checkpoint exactly when finishing is off.
        var originalPhotographicFinish = project.Settings.TextureColourEnhancement == 0 && project.Settings.TextureSeamBlendPixels == 0;
        object fingerprint = originalPhotographicFinish ? inputs : new Dictionary<string, object?>
        {
            ["inputs"] = inputs,
            ["colourFinishVersion"] = 2,
            ["seamSofteningVersion"] = 2,
            ["textureSeamBlendPixels"] = project.Settings.TextureSeamBlendPixels,
            ["textureColourEnhancement"] = project.Settings.TextureColourEnhancement
        };
        // Identity grades retain all existing checkpoints. A changed recipe only invalidates finishing.
        if (project.Settings.ColourGrade is { IsIdentity: false } grade)
        {
            grade.Validate();
            fingerprint = new Dictionary<string, object?>
            {
                ["photographic"] = fingerprint,
                ["colourGrade"] = grade
            };
        }

        if (project.Settings.TextureRestoration is { Strokes.Count: > 0 } || project.Settings.TextureCorrectLensFlare)
        {
            inputs["photoRestorationVersion"] = 1;
            inputs["textureRestoration"] = project.Settings.TextureRestoration;
            inputs["textureCorrectLensFlare"] = project.Settings.TextureCorrectLensFlare;
        }

        string? layoutArtifact = null;
        context.Trace.EndOperation();
        var texture = context.Build("texture", fingerprint, dir =>
                {
                    var surface = context.ReadData<Surface>(store.PathFor(meshPath + "/mesh.json"));
                    using var planes = new SemanticPlaneLease(semantics.Read(context), context.Work, context.Cancellation,
                        includeSky: project.Settings.TextureSuppressSky);
                    var semanticMaps = planes.Maps;
                    TextureLayout? layout = null;
                    var layoutInputs = new Dictionary<string, object?>
                    {
                        ["meshPath"] = meshPath,
                        ["alignment"] = alignment,
                        ["textureSize"] = project.Settings.TextureSize,
                        ["texturePackingDivisor"] = project.Settings.TexturePackingDivisor,
                        ["texturePriority"] = project.Settings.TexturePriority,
                        ["computeBackend"] = project.Settings.ComputeBackend,
                        ["computeImplementation"] = inputs["computeImplementation"],
                        ["packingImplementation"] = inputs["packingImplementation"],
                        ["optimiseVegetation"] = project.Settings.OptimiseVegetation,
                        ["vegetationClassificationVersion"] = 1,
                        ["vegetationBudgetVersion"] = 2,
                        ["chartLabelSmoothingVersion"] = 1,
                        ["chartBoundarySmoothingVersion"] = 1,
                        ["sharedVegetationVersion"] = 2,
                        ["semantics"] = semanticPath,
                        ["vegetationTextureScale"] = project.Settings.VegetationTextureScale,
                        ["textureChartFaces"] = project.Settings.TextureChartFaces,
                        ["textureChartAngle"] = project.Settings.TextureChartAngle,
                        ["textureGutter"] = project.Settings.TextureGutter
                    };
                    if (adaptive)
                    {
                        layoutInputs["adaptiveChartVersion"] = subject ? 5 : AdaptiveChartVersion;
                    }

                    TextureJointSolveFingerprint.AddInputs(layoutInputs, project.Settings.TextureJointSolve);
                    layoutArtifact = context.Build("texture-layout", layoutInputs, directory =>
                    {
                        var reduceVegetation = project.Settings.OptimiseVegetation && project.Settings.VegetationTextureScale < 1;
                        var vegetation = reduceVegetation
                            ? TextureVegetationClassifier.Classify(project, scene, surface, semanticMaps, cancellation) : null;
                        if (vegetation != null)
                        {
                            context.ReportProgress(Name, $"Confirmed vegetation in {vegetation.Count(value => value):N0}/{vegetation.Length:N0} triangles using their texture photographs.");
                        }

                        layout = layoutPlanner.Plan(project, scene, surface, cancellation,
                            message => context.ReportProgress(Name, message), vegetation, context.Work, progress.Report);
                        layouts.Write(Path.Combine(directory, "layout.bin"), layout, cancellation);
                    }, algorithmVersion: adaptive ? "echo-texture-layout-v16-adaptive"
                        : TextureJointSolveFingerprint.LayoutVersion(project.Settings.TextureJointSolve),
                        sources: [meshPath, alignment, semanticPath]);
                    if (layout == null)
                    {
                        progress.Report(new OperationProgress("UV charts", "Loading saved UV charts…") { Steps = [] });
                        layout = layouts.Read(store.PathFor(layoutArtifact + "/layout.bin"), surface, cancellation);
                        progress.Report(new OperationProgress("Atlas packing", $"Reused {layout.Patches.Count:N0} packed UV charts.")
                        {
                            Steps = []
                        });
                    }
                    var result = textureBaker.Bake(store, project, scene, surface, Path.Combine(dir, "atlas.jpg"), cancellation,
                        message => context.ReportProgress(Name, message), operationProgress: progress.Report,
                        work: context.Work, preparedLayout: layout, semantics: semanticMaps);
                    progress.Report(new OperationProgress("Save texture", "Saving textured geometry…", 0, 3, "files") { Steps = [] });
                    fileOperations.AtomicData(Path.Combine(dir, "mesh.json"), result.Surface!, cancellation);
                    progress.Report(new OperationProgress("Save texture", "Saving UV coordinates…", 1, 3, "files"));
                    fileOperations.AtomicData(Path.Combine(dir, result.UvsFile), new TextureCoordinates { Values = result.Uvs }, cancellation);
                    progress.Report(new OperationProgress("Save texture", "Saving texture metadata…", 2, 3, "files"));
                    fileOperations.AtomicJson(Path.Combine(dir, "texture.json"), result);
                    progress.Report(new OperationProgress("Save texture", "Texture outputs saved.", 3, 3, "files"));
                }, () => new ProcessingMetadata
                {
                    SourceArtifacts = semanticPath == null
                        ? [meshPath, alignment, layoutArtifact!]
                        : [meshPath, alignment, layoutArtifact!, semanticPath]
                }, algorithmVersion: adaptive ? "echo-0.1.0-charts28-adaptive"
                    : TextureJointSolveFingerprint.TextureVersion(project.Settings.TextureJointSolve));
        context.Publish("texture", texture);
    }
}
