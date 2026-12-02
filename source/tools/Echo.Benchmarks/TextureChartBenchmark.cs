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
        if (args.Length != 4 || args[3] is not ("source-boundaries" or "geometry" or "allocation"))
        {
            throw new EchoException("Usage: texture-charts MESH_JSON OUTPUT_DIRECTORY MAXIMUM_FACES source-boundaries|geometry|allocation", 2);
        }

        var maximum = int.Parse(args[2], CultureInfo.InvariantCulture);
        var settings = new Settings { TextureChartFaces = maximum, TextureSize = 8192, ComputeBackend = ComputeBackend.Cpu };
        settings.Validate();
        var output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        var mesh = artifacts.Read<Surface>(Path.GetFullPath(args[0]));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        TextureChartReport? report = null;
        var timer = Stopwatch.StartNew();
        var patches = builder.Build(new ProjectData { Settings = settings }, new ReconstructionScene(), mesh,
            cancellation.Token, progress: Console.WriteLine, chartReport: value => report = value,
            boundaryPolicy: args[3] switch
            {
                "source-boundaries" => TextureChartBoundaryPolicy.Source,
                "geometry" => TextureChartBoundaryPolicy.Geometry,
                _ => TextureChartBoundaryPolicy.Allocation
            });
        var chartSeconds = timer.Elapsed.TotalSeconds;
        var json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        File.WriteAllText(Path.Combine(output, "charts.json"), JsonSerializer.Serialize(report, json));
        layouts.Write(Path.Combine(output, "charts.bin"), new TextureLayout { Patches = patches }, cancellation.Token);
        TextureCompletionBudget.Apply(patches, TextureCompletionBudget.Classify(mesh), cancellation.Token);
        timer.Restart();
        const int Size = 4096;
        var scale = packer.Pack(patches, Size, 2, cancellation.Token, Console.WriteLine, ComputeBackend.Cpu);
        var packingSeconds = timer.Elapsed.TotalSeconds;
        var audit = TextureChartPackingAudit.Measure(mesh, patches, scale, Size, cancellation.Token);
        var result = new TextureChartBenchmarkResult(args[3], maximum, Size, chartSeconds, packingSeconds, report!, audit);
        var text = JsonSerializer.Serialize(result, json);
        File.WriteAllText(Path.Combine(output, "result.json"), text);
        layouts.Write(Path.Combine(output, "layout.bin"), new TextureLayout
        {
            Patches = patches,
            MinimumAtlasSize = Size,
            GutterPixels = 2,
            TexelsPerWorldUnit = scale,
            BaselineTexelsPerWorldUnit = scale
        }, cancellation.Token);
        Console.WriteLine(text);
        var invalid = audit.FoldedTriangles != 0 || audit.OverlappingPixelSamples != 0
            || audit.MissingFaces != 0 || audit.RepeatedFaces != 0;
        return invalid ? 1 : 0;
    }
}
