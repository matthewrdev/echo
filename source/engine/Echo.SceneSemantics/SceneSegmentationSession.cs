using Echo.Models;
using Echo.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;
using Echo.Telemetry;

namespace Echo.SceneSemantics;

public sealed class SceneSegmentationSession : ISceneSegmentationSession
{
    private readonly InferenceSession session;
    private readonly IRasterImageService images;
    private readonly IPerformanceTrace? trace;
    private readonly PerformanceBackend inferenceBackend;

    public SceneSegmentationSession(string modelPath, IRasterImageService images, IPerformanceTrace? trace = null, bool useCoreML = false)
    {
        this.images = images;
        this.trace = trace;
        inferenceBackend = useCoreML ? PerformanceBackend.Mixed : PerformanceBackend.Cpu;
        using var options = new SessionOptions { IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount), InterOpNumThreads = 1 };
        if (useCoreML)
        {
            var cache = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelPath))!, "coreml-mlprogram-all-static-1");
            Directory.CreateDirectory(cache);
            options.AppendExecutionProvider("CoreML", new Dictionary<string, string>
            {
                ["ModelFormat"] = "MLProgram",
                ["MLComputeUnits"] = "ALL",
                ["RequireStaticInputShapes"] = "1",
                ["ModelCacheDirectory"] = cache
            });
        }

        session = new InferenceSession(modelPath, options);
    }

    /// <summary>
    /// Runs segmentation over overlapping tiles of an aspect-preserving resize, adds rock from one
    /// whole-photograph pass for context, then raises vegetation where the photograph is green.
    /// </summary>
    public SemanticMap Segment(string imagePath, string imageId, int resolutionDivisor, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        trace?.Operation(new OperationProgress("Prepare semantic image", "Decoding and normalizing photograph"), PerformanceBackend.Cpu);
        using var bitmap = images.Decode(imagePath);
        var size = SemanticTileLayout.Resolve(bitmap.Width, bitmap.Height, resolutionDivisor);
        using var resized = bitmap.Resize(new SKImageInfo(size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear));
        if (resized == null)
        {
            throw new EchoException("Unable to resize the semantic input image.", 5);
        }

        var pixels = images.BorrowPixels(resized, out var swapRedBlue);
        SemanticTileAccumulator? accumulator = null;
        var cellSize = 0;
        var input = new DenseTensor<float>(new[] { 1, 3, SemanticTileConstants.TileSize, SemanticTileConstants.TileSize });
        foreach (var top in SemanticTileLayout.Origins(size.Height))
        {
            foreach (var left in SemanticTileLayout.Origins(size.Width))
            {
                var tile = SegmentTile(pixels, size.Width, left, top, input, imageId, cancellation, swapRedBlue);
                if (accumulator == null)
                {
                    cellSize = ResolveCellSize(tile);
                    accumulator = new SemanticTileAccumulator(size.Width / cellSize, size.Height / cellSize);
                }

                accumulator.Add(tile, left / cellSize, top / cellSize);
            }
        }

        var planes = accumulator!.Build();
        using (var whole = resized.Resize(new SKImageInfo(SemanticTileConstants.TileSize, SemanticTileConstants.TileSize), new SKSamplingOptions(SKFilterMode.Linear)))
        {
            if (whole == null)
            {
                throw new EchoException("Unable to resize the semantic context image.", 5);
            }

            var contextPixels = images.BorrowPixels(whole, out var contextSwap);
            planes.MergeContextRock(SegmentTile(contextPixels, SemanticTileConstants.TileSize, 0, 0, input, imageId, cancellation, contextSwap));
            GC.KeepAlive(whole);
        }

        trace?.Operation(new OperationProgress("Measure green foliage", "Combining photographed foliage colour with scene classes"), PerformanceBackend.Cpu);
        var green = VegetationColourIndex.GreenFraction(pixels, size.Width, size.Height, cellSize);
        GC.KeepAlive(resized);
        VegetationColourIndex.Fuse(planes, green);
        return planes.ToMap(imageId);
    }

    private SemanticMap SegmentTile(ReadOnlySpan<SKColor> pixels, int imageWidth, int left, int top, DenseTensor<float> input,
        string imageId, CancellationToken cancellation, bool swapRedBlue)
    {
        cancellation.ThrowIfCancellationRequested();
        const int tileSize = SemanticTileConstants.TileSize;
        const int plane = tileSize * tileSize;
        var buffer = input.Buffer.Span;
        for (var y = 0; y < tileSize; y++)
        {
            var source = (top + y) * imageWidth + left;
            for (var x = 0; x < tileSize; x++)
            {
                var colour = pixels[source + x];
                var index = y * tileSize + x;
                buffer[index] = ((swapRedBlue ? colour.Blue : colour.Red) / 255f - .485f) / .229f;
                buffer[plane + index] = (colour.Green / 255f - .456f) / .224f;
                buffer[2 * plane + index] = ((swapRedBlue ? colour.Red : colour.Blue) / 255f - .406f) / .225f;
            }
        }

        using var runOptions = new RunOptions();
        using var registration = cancellation.Register(() => runOptions.Terminate = true);
        trace?.Operation(new OperationProgress("Semantic inference", "Classifying sky, rock and vegetation"), inferenceBackend);
        using var output = Run(input, runOptions, cancellation);
        cancellation.ThrowIfCancellationRequested();
        var logits = output.First().AsTensor<float>();
        var dimensions = logits.Dimensions;
        if (dimensions.Length != 4 || dimensions[0] != 1 || dimensions[1] != 150)
        {
            throw new EchoException("The scene model must produce ADE20K logits [1,150,height,width].", 5);
        }

        trace?.Operation(new OperationProgress("Decode semantic probabilities", "Combining semantic classes"), PerformanceBackend.Cpu);
        var values = logits is DenseTensor<float> dense ? dense.Buffer.Span : logits.ToArray();
        return SemanticProbabilities.Decode(imageId, dimensions[3], dimensions[2], values);
    }

    private int ResolveCellSize(SemanticMap tile)
    {
        var square = tile.Width == tile.Height && tile.Width > 0;
        var cellSize = square ? SemanticTileConstants.TileSize / tile.Width : 0;
        var aligned = cellSize > 0 && SemanticTileConstants.TileSize % tile.Width == 0
            && SemanticTileConstants.Alignment % cellSize == 0;
        if (!aligned)
        {
            throw new EchoException($"The scene model produced an unsupported {tile.Width}x{tile.Height} output for {SemanticTileConstants.TileSize}px tiles.", 5);
        }

        return cellSize;
    }

    private IDisposableReadOnlyCollection<DisposableNamedOnnxValue> Run(DenseTensor<float> input, RunOptions options, CancellationToken cancellation)
    {
        try
        {
            return session.Run([NamedOnnxValue.CreateFromTensor("pixel_values", input)], ["logits"], options);
        }
        catch (OnnxRuntimeException) when (cancellation.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellation);
        }
    }

    public void Dispose() => session.Dispose();
}
