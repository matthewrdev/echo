using Echo.Models;
using Echo.Imaging;
using Microsoft.ML.OnnxRuntime;
using System.Buffers;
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
    public SemanticMap Segment(string imagePath, string imageId, SemanticInferencePlan plan, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        trace?.Operation(new OperationProgress("Prepare semantic image", "Decoding and normalizing photograph"), PerformanceBackend.Cpu);
        using var bitmap = images.Decode(imagePath);
        if (plan.Mode == SemanticMode.Off)
        {
            throw new InvalidOperationException("Disabled classification cannot run inference.");
        }

        var size = plan.Mode == SemanticMode.SinglePass
            ? new SemanticImageSize(SemanticTileConstants.TileSize, SemanticTileConstants.TileSize)
            : SemanticTileLayout.Resolve(bitmap.Width, bitmap.Height, plan.ResolutionDivisor);
        using var resized = bitmap.Resize(new SKImageInfo(size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear));
        if (resized == null)
        {
            throw new EchoException("Unable to resize the semantic input image.", 5);
        }

        var shape = session.OutputMetadata["logits"].Dimensions;
        var valid = shape.Length == 4 && shape[0] == 1 && shape[1] == 150;
        if (!valid)
        {
            throw new EchoException("The scene model must produce ADE20K logits [1,150,height,width].", 5);
        }

        var cellSize = ResolveCellSize(shape[3], shape[2]);
        using var output = OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, [1, 150, shape[2], shape[3]]);
        const int length = 3 * SemanticTileConstants.TileSize * SemanticTileConstants.TileSize;
        var rented = ArrayPool<float>.Shared.Rent(length);
        try
        {
            var buffer = rented.AsMemory(0, length);
            using var input = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance, buffer, [1, 3, SemanticTileConstants.TileSize, SemanticTileConstants.TileSize]);
            using var options = new RunOptions();
            using var registration = cancellation.Register(() => options.Terminate = true);
            var inference = new SemanticTileInference(session, input, output, options, cancellation, shape[3], shape[2]);
            return Classify(resized, size, cellSize, inference, imageId, plan);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented, clearArray: true);
            GC.KeepAlive(resized);
        }
    }

    private SemanticMap Classify(SKBitmap resized, SemanticImageSize size, int cellSize, SemanticTileInference inference,
        string imageId, SemanticInferencePlan plan)
    {
        var pixels = images.BorrowPixels(resized, out var swapRedBlue);
        var width = size.Width / cellSize;
        var height = size.Height / cellSize;
        SemanticProbabilityPlanes planes;
        if (plan.Mode == SemanticMode.Full)
        {
            var tiles = new SemanticTileAccumulator(width, height);
            Refine(tiles, null);
            planes = tiles.Build();
            planes.MergeContextRock(Context());
        }
        else
        {
            planes = new SemanticProbabilityPlanes(width, height);
            // Inference reuses the output buffers. Copy all three planes before requesting a tile.
            var whole = plan.Mode == SemanticMode.SinglePass
                ? SegmentTile(pixels, size.Width, 0, 0, inference, swapRedBlue)
                : Context();
            planes.PopulateFrom(whole);
            if (plan.Mode == SemanticMode.Lightweight && (size.Width > SemanticTileConstants.TileSize || size.Height > SemanticTileConstants.TileSize))
            {
                Refine(null, planes);
            }
        }

        trace?.Operation(new OperationProgress("Measure green foliage", "Combining photographed foliage colour with scene classes"), PerformanceBackend.Cpu);
        var green = VegetationColourIndex.GreenFraction(pixels, size.Width, size.Height, cellSize);
        VegetationColourIndex.Fuse(planes, green);
        return planes.ToMap(imageId);

        SemanticMap Context()
        {
            const int edge = SemanticTileConstants.TileSize;
            using var whole = resized.Resize(new SKImageInfo(edge, edge), new SKSamplingOptions(SKFilterMode.Linear))
                ?? throw new EchoException("Unable to resize the semantic context image.", 5);
            var contextPixels = images.BorrowPixels(whole, out var contextSwap);
            var result = SegmentTile(contextPixels, edge, 0, 0, inference, contextSwap);
            GC.KeepAlive(whole);
            return result;
        }

        void Refine(SemanticTileAccumulator? tiles, SemanticProbabilityPlanes? coarse)
        {
            var source = images.BorrowPixels(resized, out var swap);
            var edge = SemanticTileConstants.TileSize / cellSize;
            var columns = SemanticTileLayout.Origins(size.Width);
            foreach (var top in SemanticTileLayout.Origins(size.Height))
            {
                foreach (var left in columns)
                {
                    var x = left / cellSize;
                    var y = top / cellSize;
                    if (coarse != null && !SemanticRefinement.NeedsTile(coarse, x, y, edge, plan.RefineMaterials))
                    {
                        continue;
                    }

                    tiles ??= new SemanticTileAccumulator(width, height);
                    tiles.Add(SegmentTile(source, size.Width, left, top, inference, swap), x, y);
                }
            }

            if (coarse != null)
            {
                tiles?.ApplyRefinements(coarse);
            }
        }
    }

    private SemanticMap SegmentTile(ReadOnlySpan<SKColor> pixels, int imageWidth, int left, int top, SemanticTileInference inference, bool swapRedBlue)
    {
        var buffer = inference.Input;
        const int tileSize = SemanticTileConstants.TileSize;
        const int plane = tileSize * tileSize;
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

        trace?.Operation(new OperationProgress("Semantic inference", "Classifying sky, rock and vegetation"), inferenceBackend);
        inference.Run();
        trace?.Operation(new OperationProgress("Decode semantic probabilities", "Combining semantic classes"), PerformanceBackend.Cpu);
        return inference.Decode();
    }

    private int ResolveCellSize(int width, int height)
    {
        var square = width == height && width > 0;
        var cellSize = square ? SemanticTileConstants.TileSize / width : 0;
        var aligned = cellSize > 0 && SemanticTileConstants.TileSize % width == 0
            && SemanticTileConstants.Alignment % cellSize == 0;
        if (!aligned)
        {
            throw new EchoException($"The scene model produced an unsupported {width}x{height} output for {SemanticTileConstants.TileSize}px tiles.", 5);
        }

        return cellSize;
    }

    public void Dispose() => session.Dispose();
}
