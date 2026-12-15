using Echo.Export;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Tiles;
using Echo.Texturing;

namespace Echo.Pipeline.Exporting;

/// <summary>Packages the textured model or LOD tiles and publishes export metadata.</summary>
public sealed class ExportStage : IPipelineStage
{
    private readonly IFileOperations fileOperations;
    private readonly IJsonCodec jsonCodec;
    private readonly IGlbWriter glbWriter;
    private readonly ITilePackageWriter tiles;

    public ExportStage(IFileOperations fileOperations, IJsonCodec jsonCodec, IGlbWriter glbWriter, ITilePackageWriter tiles)
    {
        this.fileOperations = fileOperations;
        this.jsonCodec = jsonCodec;
        this.glbWriter = glbWriter;
        this.tiles = tiles;
    }

    public string Name => "export";
    public int Order => 8;

    public void Execute(RunContext context)
    {
        var project = context.ProcessingProject;
        var images = context.Images;
        var store = context.Store;
        var alignment = context.Artifact("alignment");
        var scene = context.Scene();
        var meshPath = context.Artifact("mesh");
        var texture = context.Artifact("texture");
        var cloudPath = context.Artifact("cloud");
        var fusionPath = context.Artifact("fusion");
        var inputs = new Dictionary<string, object?>
        {
            ["descriptionVersion"] = 4,
            // Version 2 adds vertex normals and the unlit material to every GLB this stage writes.
            ["glbProfileVersion"] = 2,
            ["texture"] = texture,
            ["meshPath"] = meshPath,
            ["alignment"] = alignment,
            ["exportValidate"] = project.Settings.ExportValidate
        };
        if (project.Settings.ProcessingKind == ProcessingKind.Lod)
        {
            inputs["tilePackageVersion"] = 1;
        }

        var export = context.Build("export", inputs, dir =>
                {
                    var tex = jsonCodec.Read<TextureResult>(store.PathFor(texture + "/texture.json"));
                    var surface = context.ReadData<Surface>(store.PathFor(tex.MeshFile == null
                        ? meshPath + "/mesh.json" : texture + "/" + tex.MeshFile));
                    var uvs = context.ReadData<TextureCoordinates>(store.PathFor(texture + "/" + tex.UvsFile)).Values;
                    using var meshReportStream = File.OpenRead(store.PathFor(meshPath + "/mesh.report.json"));
                    using var meshReport = System.Text.Json.JsonDocument.Parse(meshReportStream);
                    var hasTopology = meshReport.RootElement.TryGetProperty("topology", out var topology);

                    using var atlas = File.OpenRead(store.PathFor(texture + "/atlas.jpg"));
                    glbWriter.Write(Path.Combine(dir, "cliff.glb"), surface, uvs, atlas);
                    fileOperations.AtomicJson(Path.Combine(dir, "cliff.geo.json"),
                        GeoreferenceSidecar.Create(scene.Frame, scene.Origin, scene.Cameras, scene.Warnings));
                    fileOperations.AtomicJson(Path.Combine(dir, "cliff.report.json"), new
                    {
                        schemaVersion = 2,
                        imageCount = images.Count,
                        cameras = scene.Cameras.Count,
                        points = scene.Points.Count,
                        scene.Bundle,
                        faces = surface.Faces.Count,
                        inferredColourFaces = surface.SourceImages.Count(string.IsNullOrEmpty),
                        closeHull = project.Settings.MeshCompleteSurface && project.Settings.MeshCloseHull,
                        topology = hasTopology ? (System.Text.Json.JsonElement?)topology : null,
                        textureSize = tex.Size,
                        tex.CoverageFraction,
                        scene.Unplaced,
                        warnings = scene.Warnings,
                        geometry = GeometryDescription(project.Settings.MeshCompleteSurface, project.Settings.MeshCloseHull),
                        alignment,
                        cloud = cloudPath,
                        fusion = fusionPath,
                        requestedTriangles = project.Settings.FaceLimit,
                        triangleBudgetIsCeiling = true,
                        targetReached = surface.Faces.Count <= project.Settings.FaceLimit
                    });
                    if (project.Settings.ExportValidate)
                    {
                        glbWriter.Inspect(Path.Combine(dir, "cliff.glb"));
                    }

                    if (project.Settings.ProcessingKind == ProcessingKind.Lod)
                    {
                        tiles.Write(store, texture, Path.Combine(dir, "lod"), context.Data, project.Settings.ExportValidate, context.Cancellation);
                    }
                }, sources: [texture, meshPath, alignment, cloudPath, fusionPath]);
        context.Publish("export", export);
    }

    private string GeometryDescription(bool completeSurface, bool closeHull)
    {
        var completion = completeSurface
            ? closeHull
                ? "Screened Poisson completion retains the closed inferred hull, including unseen back and bottom surfaces. Explicit crop cuts remain open. Consult mesh topology for the measured closure result. "
                : "Screened Poisson gap completion is bounded to the observed neighbourhood; completed regions are inferred geometry. "
            : "Missing-surface inference is disabled; gaps in observed geometry remain open. ";
        return "Multiview-validated dense cloud, uncertainty-aware TSDF, consistent tetrahedral extraction, and adaptive simplification. "
            + completion
            + "Unseen regions retain geometry with smoothly interpolated boundary colours. Graph-cut photographic regions, exposure and seam correction, antialiased charts with padded gutters and mipmap filtering.";
    }
}
