using Echo.Imaging;
using Echo.Telemetry;
using Echo.Models;
using Microsoft.ML.OnnxRuntime;

namespace Echo.SceneSemantics;

public sealed class SceneSegmenter : ISceneSegmenter
{
    public const string CoreMLImplementation = "onnx-coreml-mlprogram-all-static-1";
    private readonly IRasterImageService images;
    private readonly IPerformanceTrace trace;

    public SceneSegmenter(IRasterImageService images, IPerformanceTrace trace)
    {
        this.images = images;
        this.trace = trace;
    }

    public string GetImplementation(ComputeBackend backend)
    {
        if (backend == ComputeBackend.Cpu || !OperatingSystem.IsMacOS())
        {
            return "onnx-cpu-1";
        }

        return OrtEnv.Instance().GetAvailableProviders().Contains("CoreMLExecutionProvider", StringComparer.Ordinal)
            ? CoreMLImplementation : "onnx-cpu-1";
    }

    public ISceneSegmentationSession Open(string modelPath, ComputeBackend backend = ComputeBackend.Auto,
        SemanticModelKind kind = SemanticModelKind.Scene)
    {
        var useCoreML = GetImplementation(backend) == CoreMLImplementation;
        return kind == SemanticModelKind.Sky
            ? new SkySegmentationSession(modelPath, images, trace, useCoreML)
            : new SceneSegmentationSession(modelPath, images, trace, useCoreML);
    }
}
