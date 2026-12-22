using Echo.Imaging;
using Echo.Models;
using Echo.Telemetry;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace Echo.SceneSemantics;

/// <summary>One DeepLab prediction per photograph, refined at the requested mask resolution.</summary>
public sealed class SkySegmentationSession : ISceneSegmentationSession
{
    internal const int Side = 320;
    private readonly IRasterImageService images;
    private readonly IPerformanceTrace trace;
    private readonly InferenceSession session;
    private readonly SemaphoreSlim slots = new(2, 2);
    private readonly PerformanceBackend backend;

    public SkySegmentationSession(string modelPath, IRasterImageService images, IPerformanceTrace trace, bool useCoreML)
    {
        this.images = images;
        this.trace = trace;
        backend = useCoreML ? PerformanceBackend.Mixed : PerformanceBackend.Cpu;
        using var options = new SessionOptions { IntraOpNumThreads = Echo.Resources.ResourceSizing.Workers(4), InterOpNumThreads = 1 };
        options.AddFreeDimensionOverrideByName("batch", 1);
        if (useCoreML)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(modelPath))!;
            var cache = Directory.CreateDirectory(Path.Combine(directory, "sky-coreml-mlprogram-all-static-1"));
            options.AppendExecutionProvider("CoreML", new Dictionary<string, string>
            {
                ["ModelFormat"] = "MLProgram",
                ["MLComputeUnits"] = "ALL",
                ["RequireStaticInputShapes"] = "1",
                ["ModelCacheDirectory"] = cache.FullName
            });
        }

        session = new InferenceSession(modelPath, options);
    }

    public SceneObjectMask SegmentObjects(string imagePath, CancellationToken cancellation)
    {
        throw new InvalidOperationException("Object detection requires the scene model.");
    }

    public SemanticMap Segment(string imagePath, string imageId, SemanticInferencePlan plan, CancellationToken cancellation,
        CameraPose? georeferencedPose = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (plan.Model != SemanticModelKind.Sky)
        {
            throw new InvalidOperationException("Only Optimised sky can use the sky model.");
        }

        using var image = images.Decode(imagePath);
        var size = SemanticTileLayout.Resolve(image.Width, image.Height, plan.ResolutionDivisor);
        var width = size.Width / SemanticTileConstants.Alignment;
        var height = size.Height / SemanticTileConstants.Alignment;
        var values = Predict(image, cancellation);
        cancellation.ThrowIfCancellationRequested();
        var count = checked(width * height);
        var map = new SemanticMap
        {
            ImageId = imageId,
            Width = width,
            Height = height,
            Sky = new byte[count],
            Rock = new byte[count],
            Vegetation = new byte[count]
        };
        // No cell reaches 10% sky confidence. Skip the larger guidance image.
        if (values.Max() < -2.3f)
        {
            return map;
        }

        using var guidance = trace.Begin("Refine sky boundaries", PerformanceSpanKind.Operation, PerformanceBackend.Cpu);
        using var grid = Resize(image, 2 * width, 2 * height);
        var samples = images.BorrowPixels(grid, out var swap);
        var horizon = new SkyElevation(georeferencedPose, image.Width, image.Height, width, height);
        SkyMaskRefinement.Apply(map, values, samples, swap, horizon, cancellation);
        GC.KeepAlive(grid);
        return map;
    }

    private float[] Predict(SKBitmap image, CancellationToken cancellation)
    {
        using var rgb = Resize(image, Side, Side);
        var pixels = images.BorrowPixels(rgb, out var swap);
        using var tensor = OrtValue.CreateAllocatedTensorValue(OrtAllocator.DefaultInstance, TensorElementType.Float, [1, 3, Side, Side]);
        var input = tensor.GetTensorMutableDataAsSpan<float>();
        for (var i = 0; i < pixels.Length; i++)
        {
            var pixel = pixels[i];
            input[i] = (swap ? pixel.Blue : pixel.Red) / 255f;
            input[i + Side * Side] = pixel.Green / 255f;
            input[i + Side * Side * 2] = (swap ? pixel.Red : pixel.Blue) / 255f;
        }

        GC.KeepAlive(rgb);
        using var run = new RunOptions();
        using var registration = cancellation.Register(() => run.Terminate = true);
        slots.Wait(cancellation);
        try
        {
            using var measure = trace.Begin("Semantic inference", PerformanceSpanKind.Operation, backend);
            using var result = session.Run(run, [session.InputNames[0]], [tensor], [session.OutputNames[0]]);
            var logits = result.First().GetTensorDataAsSpan<float>();
            if (logits.Length != Side * Side)
            {
                throw new EchoException("Expected a 320 × 320 sky mask from the sky model.", 5);
            }

            return logits.ToArray();
        }
        catch (OnnxRuntimeException) when (cancellation.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellation);
        }
        finally
        {
            slots.Release();
        }
    }

    private SKBitmap Resize(SKBitmap source, int width, int height)
    {
        return source.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKFilterMode.Linear))
            ?? throw new EchoException("Unable to resize the photograph for sky masking.", 5);
    }

    public void Dispose()
    {
        session.Dispose();
        slots.Dispose();
    }
}
