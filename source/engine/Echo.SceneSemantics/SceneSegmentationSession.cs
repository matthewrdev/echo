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
    private readonly SemaphoreSlim inferenceSlots = new(2, 2);
    private readonly IRasterImageService images;
    private readonly IPerformanceTrace? trace;
    private readonly PerformanceBackend inferenceBackend;

    public SceneSegmentationSession(string modelPath, IRasterImageService images, IPerformanceTrace? trace = null, bool useCoreML = false)
    {
        this.images = images;
        this.trace = trace;
        inferenceBackend = useCoreML ? PerformanceBackend.Mixed : PerformanceBackend.Cpu;
        using var options = new SessionOptions { IntraOpNumThreads = Echo.Resources.ResourceSizing.Workers(4), InterOpNumThreads = 1 };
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

    public SceneObjectMask SegmentObjects(string imagePath, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        const int edge = SemanticTileConstants.TileSize;
        using var bitmap = images.Decode(imagePath);
        using var resized = bitmap.Resize(new SKImageInfo(edge, edge), new SKSamplingOptions(SKFilterMode.Linear))
            ?? throw new EchoException("Unable to resize the photograph.", 5);
        var shape = session.OutputMetadata["logits"].Dimensions;
        var valid = shape.Length == 4 && shape[0] == 1;
        if (!valid || shape[1] != 150)
        {
            throw new EchoException("Expected ADE20K output logits.", 5);
        }

        ResolveCellSize(shape[3], shape[2]);
        using var output = OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, [1, 150, shape[2], shape[3]]);
        using var input = OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, [1, 3, edge, edge]);
        using var options = new RunOptions();
        using var registration = cancellation.Register(() => options.Terminate = true);
        var inference = new SemanticTileInference(session, input, output, options, cancellation, shape[3], shape[2]);
        var pixels = images.BorrowPixels(resized, out var swapRedBlue);
        RunTile(pixels, edge, 0, 0, inference, swapRedBlue, cancellation);
        GC.KeepAlive(resized);
        return SceneObjectClassification.Decode(shape[3], shape[2], output.GetTensorDataAsSpan<float>());
    }

    /// <summary>
    /// Runs segmentation over overlapping tiles of an aspect-preserving resize, adds rock from one
    /// whole-photograph pass for context, then raises vegetation where the photograph is green.
    /// </summary>
    public SemanticMap Segment(string imagePath, string imageId, SemanticInferencePlan plan, CancellationToken cancellation,
        CameraPose? georeferencedPose = null)
    {
        cancellation.ThrowIfCancellationRequested();
        trace?.Operation(new OperationProgress("Prepare semantic image", "Decoding and normalizing photograph"), PerformanceBackend.Cpu);
        using var bitmap = images.Decode(imagePath);
        if (plan.Mode == SemanticMode.Off || plan.Model != SemanticModelKind.Scene)
        {
            throw new InvalidOperationException("This classification mode cannot use the scene model.");
        }

        var size = plan.Mode == SemanticMode.SinglePass
            ? new SemanticImageSize(SemanticTileConstants.TileSize, SemanticTileConstants.TileSize)
            : SemanticTileLayout.Resolve(bitmap.Width, bitmap.Height, plan.ResolutionDivisor);
        using var resized = bitmap.Resize(new SKImageInfo(size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear));
        if (resized == null)
        {
            throw new EchoException("Unable to resize the semantic input image.", 5);
        }

        bitmap.Dispose();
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
            var multipleTiles = size.Width > SemanticTileConstants.TileSize || size.Height > SemanticTileConstants.TileSize;
            using var alternate = multipleTiles && Echo.Resources.ResourceSizing.Processors() >= 4
                ? OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, [1, 150, shape[2], shape[3]])
                : null;
            var second = alternate == null ? null
                : new SemanticTileInference(session, input, alternate, options, cancellation, shape[3], shape[2]);
            trace?.EndOperation();
            return Classify(resized, size, cellSize, inference, second, imageId, plan, cancellation);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented, clearArray: true);
            GC.KeepAlive(resized);
        }
    }

    private SemanticMap Classify(SKBitmap resized, SemanticImageSize size, int cellSize, SemanticTileInference inference,
        SemanticTileInference? second, string imageId, SemanticInferencePlan plan, CancellationToken cancellation)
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
            if (!plan.FullSkyOnly)
            {
                planes.MergeContextRock(Context());
            }
        }
        else
        {
            planes = new SemanticProbabilityPlanes(width, height);
            // Inference reuses the output buffers. Copy all three planes before requesting a tile.
            var whole = plan.Mode == SemanticMode.SinglePass
                ? SegmentTile(pixels, size.Width, 0, 0, inference, swapRedBlue, cancellation)
                : Context();
            planes.PopulateFrom(whole);
            var multipleTiles = size.Width > SemanticTileConstants.TileSize || size.Height > SemanticTileConstants.TileSize;
            if (plan.Mode != SemanticMode.SinglePass && multipleTiles)
            {
                Refine(null, planes);
            }
        }

        using var foliage = trace?.Begin("Measure green foliage", PerformanceSpanKind.Operation);
        var green = VegetationColourIndex.GreenFraction(pixels, size.Width, size.Height, cellSize);
        VegetationColourIndex.Fuse(planes, green);
        return planes.ToMap(imageId);

        SemanticMap Context()
        {
            const int edge = SemanticTileConstants.TileSize;
            using var whole = resized.Resize(new SKImageInfo(edge, edge), new SKSamplingOptions(SKFilterMode.Linear))
                ?? throw new EchoException("Unable to resize the semantic context image.", 5);
            var contextPixels = images.BorrowPixels(whole, out var contextSwap);
            var result = SegmentTile(contextPixels, edge, 0, 0, inference, contextSwap, cancellation);
            GC.KeepAlive(whole);
            return result;
        }

        void Refine(SemanticTileAccumulator? tiles, SemanticProbabilityPlanes? coarse)
        {
            var source = images.BorrowPixels(resized, out var swap);
            var edge = SemanticTileConstants.TileSize / cellSize;
            var columns = SemanticTileLayout.Origins(size.Width);
            var rows = SemanticTileLayout.Origins(size.Height);
            IEnumerable<SemanticTileOrigin> origins;
            if (coarse != null && plan.HybridSky)
            {
                using var guidance = trace?.Begin("Refine sky boundaries", PerformanceSpanKind.Operation, PerformanceBackend.Cpu);
                origins = HybridSkyRefinement.Plan(coarse, source, cellSize, cancellation);
            }
            else if (coarse != null && !plan.RefineMaterials)
            {
                origins = SkyTileLayout.Plan(coarse, cellSize, cancellation);
            }
            else
            {
                origins = from top in rows
                          from left in columns
                          where coarse == null || SemanticRefinement.NeedsTile(coarse, left / cellSize, top / cellSize, edge, true)
                          select new SemanticTileOrigin(left, top);
            }

            var current = inference;
            var processed = 0;
            Task? pending = null;
            try
            {
                foreach (var origin in origins)
                {
                    var x = origin.Left / cellSize;
                    var y = origin.Top / cellSize;
                    processed++;
                    tiles ??= new SemanticTileAccumulator(width, height);
                    RunTile(source, size.Width, origin.Left, origin.Top, current, swap, cancellation);
                    if (second == null)
                    {
                        tiles.Add(Decode(current), x, y);
                        continue;
                    }

                    // Only the output is double buffered. A single ordered
                    // consumer blends the previous tile during the next run.
                    pending?.GetAwaiter().GetResult();
                    var completed = current;
                    pending = Task.Run(() => tiles.Add(Decode(completed), x, y), cancellation);
                    current = current == inference ? second : inference;
                }
            }
            finally
            {
                // Never release an ONNX output while the decoder is reading it.
                pending?.GetAwaiter().GetResult();
            }

            trace?.Measurement("Detailed tiles processed", processed, "tiles");
            trace?.Measurement("Detailed tiles skipped", columns.Count * rows.Count - processed, "tiles");
            if (coarse != null)
            {
                tiles?.ApplyRefinements(coarse);
            }
        }
    }

    private SemanticMap SegmentTile(ReadOnlySpan<SKColor> pixels, int imageWidth, int left, int top, SemanticTileInference inference, bool swapRedBlue, CancellationToken cancellation)
    {
        RunTile(pixels, imageWidth, left, top, inference, swapRedBlue, cancellation);
        return Decode(inference);
    }

    private SemanticMap Decode(SemanticTileInference inference)
    {
        // The decoder can run concurrently with the next tile on another thread.
        using var decoding = trace?.Begin("Decode semantic probabilities", PerformanceSpanKind.Operation);
        return inference.Decode();
    }

    private void RunTile(ReadOnlySpan<SKColor> pixels, int imageWidth, int left, int top,
        SemanticTileInference inference, bool swapRedBlue, CancellationToken cancellation)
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

        using (trace?.Begin("Wait for semantic inference slot", PerformanceSpanKind.Wait))
        {
            inferenceSlots.Wait(cancellation);
        }

        try
        {
            using var execution = trace?.Begin("Semantic inference", PerformanceSpanKind.Operation, inferenceBackend);
            inference.Run();
        }
        finally
        {
            inferenceSlots.Release();
        }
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

    public void Dispose()
    {
        session.Dispose();
        inferenceSlots.Dispose();
    }
}
