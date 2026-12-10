using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Echo.Models;
using Echo.Pipeline.Texture;
using Echo.Storage.Artifacts;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;

namespace Echo.Benchmarks;

public sealed class TextureChartBenchmark
{
    private readonly IBulkArtifactStore artifacts;
    private readonly ITexturePatchBuilder builder;
    private readonly ITexturePatchPacker packer;
    private readonly ITextureLayoutStore layouts;

    public TextureChartBenchmark(IBulkArtifactStore artifacts, ITexturePatchBuilder builder,
        ITexturePatchPacker packer, ITextureLayoutStore layouts)
    {
        this.artifacts = artifacts;
        this.builder = builder;
        this.packer = packer;
        this.layouts = layouts;
    }

    public int Run(string[] args)
    {
        var invalidArguments = args.Length < 4 || args.Length % 2 != 0
            || args[3] is not ("source-boundaries" or "geometry" or "allocation");
        if (invalidArguments)
        {
            throw new EchoException("Usage: texture-charts MESH_JSON OUTPUT_DIRECTORY MAXIMUM_FACES source-boundaries|geometry|allocation [--size N] [--gutter N] [--vegetation FACE_FLAGS] [--charts CHARTS_BIN]", 2);
        }

        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 4; index < args.Length; index += 2)
        {
            options[args[index]] = args[index + 1];
        }

        var size = options.TryGetValue("--size", out var sizeText) ? int.Parse(sizeText, CultureInfo.InvariantCulture) : 4096;
        var gutter = options.TryGetValue("--gutter", out var gutterText) ? int.Parse(gutterText, CultureInfo.InvariantCulture) : 2;

        var maximum = int.Parse(args[2], CultureInfo.InvariantCulture);
        var settings = new Settings { TextureChartFaces = maximum, TextureSize = 8192, ComputeBackend = ComputeBackend.Cpu };
        settings.Validate();
        var output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        var mesh = artifacts.Read<Surface>(Path.GetFullPath(args[0]));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        TextureChartReport? report = null;
        var timer = Stopwatch.StartNew();
        var vegetation = options.TryGetValue("--vegetation", out var vegetationPath)
            ? new FaceFlagsCodec().Read(Path.GetFullPath(vegetationPath)) : null;
        var json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        IReadOnlyList<TexturePatch> patches;
        if (options.TryGetValue("--charts", out var chartsPath))
        {
            // Reuses charts saved by an earlier run so packing experiments skip unwrapping.
            patches = layouts.Read(Path.GetFullPath(chartsPath), mesh, cancellation.Token).Patches;
            report = JsonSerializer.Deserialize<TextureChartReport>(
                File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(chartsPath))!, "charts.json")), json);
            if (vegetation != null)
            {
                // Saved charts do not keep their class; take each chart's majority.
                foreach (var patch in patches)
                {
                    patch.Vegetation = patch.Faces.Count(face => vegetation[face]) * 2 > patch.Faces.Count;
                }
            }
        }
        else
        {
            patches = builder.Build(new ProjectData { Settings = settings }, new ReconstructionScene(), mesh,
                cancellation.Token, vegetation, progress: Console.WriteLine, chartReport: value => report = value,
                boundaryPolicy: args[3] switch
                {
                    "source-boundaries" => TextureChartBoundaryPolicy.Source,
                    "geometry" => TextureChartBoundaryPolicy.Geometry,
                    _ => TextureChartBoundaryPolicy.Allocation
                });
            File.WriteAllText(Path.Combine(output, "charts.json"), JsonSerializer.Serialize(report, json));
            layouts.Write(Path.Combine(output, "charts.bin"), new TextureLayout { Patches = patches }, cancellation.Token);
        }

        var chartSeconds = timer.Elapsed.TotalSeconds;
        TextureCompletionBudget.Apply(patches, TextureCompletionBudget.Classify(mesh), cancellation.Token);
        if (vegetation != null)
        {
            // Mirrors the planner's separate-vegetation candidate at the default 25% linear scale.
            var vegetationScale = TextureVegetationBudget.ResolveScale(patches, vegetation, .25);
            var reduced = TextureVegetationBudget.Apply(patches, vegetation, vegetationScale);
            Console.WriteLine($"Vegetation budget: {reduced:N0} charts at {vegetationScale:0.###} linear scale.");
            if (options.ContainsKey("--shared-vegetation"))
            {
                // Upper bound for shared vegetation swatches: vegetation charts leave the atlas entirely.
                patches = patches.Where(patch => !TextureVegetationBudget.IsVegetation(patch, vegetation)).ToArray();
                Console.WriteLine($"Shared vegetation: packing {patches.Count:N0} non-vegetation charts only.");
            }
        }

        timer.Restart();
        var scale = packer.Pack(patches, size, gutter, cancellation.Token, Console.WriteLine, ComputeBackend.Cpu);
        var packingSeconds = timer.Elapsed.TotalSeconds;
        var audit = TextureChartPackingAudit.Measure(mesh, patches, scale, size, cancellation.Token);
        var result = new TextureChartBenchmarkResult(args[3], maximum, size, chartSeconds, packingSeconds, report!, audit);
        var text = JsonSerializer.Serialize(result, json);
        File.WriteAllText(Path.Combine(output, "result.json"), text);
        layouts.Write(Path.Combine(output, "layout.bin"), new TextureLayout
        {
            Patches = patches,
            MinimumAtlasSize = size,
            GutterPixels = gutter,
            TexelsPerWorldUnit = scale,
            BaselineTexelsPerWorldUnit = scale
        }, cancellation.Token);
        Console.WriteLine(text);
        var invalid = audit.FoldedTriangles != 0 || audit.OverlappingPixelSamples != 0
            || audit.MissingFaces != 0 || audit.RepeatedFaces != 0;
        return invalid ? 1 : 0;
    }
}
