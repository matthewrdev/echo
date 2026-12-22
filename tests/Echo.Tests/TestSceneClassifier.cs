using Echo.Models;
using Echo.SceneSemantics;

namespace Echo.Tests;

public sealed class TestSceneClassifier : ISemanticModelProvider, ISceneSegmenter, ISceneSegmentationSession
{
    private int classifications;
    public string Fingerprint => "test-model-fingerprint";
    public string FingerprintFor(SemanticModelKind kind) => kind == SemanticModelKind.Sky ? "test-sky-fingerprint" : Fingerprint;
    public SemanticModelKind? LastModel
    {
        get; private set;
    }
    public int ModelRequests
    {
        get; private set;
    }
    public int Classifications => classifications;
    public bool AllowProcessing { get; set; } = true;
    public byte VegetationProbability
    {
        get; set;
    }

    public string? FindVerified(CancellationToken cancellation, SemanticModelKind kind = SemanticModelKind.Scene) => null;

    public string EnsureAvailable(CancellationToken cancellation, Action<string>? progress = null,
        SemanticModelKind kind = SemanticModelKind.Scene)
    {
        ModelRequests++;
        if (!AllowProcessing)
        {
            throw new InvalidOperationException("Cached classifications must not load or download a model");
        }

        return "test-model";
    }

    public string Implementation { get; set; } = "test-cpu-1";

    public string GetImplementation(ComputeBackend backend) => Implementation;

    public SceneObjectMask SegmentObjects(string imagePath, CancellationToken cancellation) => throw new NotSupportedException();

    public ISceneSegmentationSession Open(string modelPath, ComputeBackend backend = ComputeBackend.Auto,
        SemanticModelKind kind = SemanticModelKind.Scene)
    {
        LastModel = kind;
        return this;
    }

    public SemanticMap Segment(string imagePath, string imageId, SemanticInferencePlan plan, CancellationToken cancellation,
        CameraPose? georeferencedPose = null)
    {
        Interlocked.Increment(ref classifications);
        if (VegetationProbability > 0)
        {
            return new SemanticMap
            {
                ImageId = imageId,
                Width = 4,
                Height = 4,
                Vegetation = Enumerable.Repeat(VegetationProbability, 16).ToArray(),
                Rock = new byte[16],
                Sky = new byte[16]
            };
        }

        return new SemanticMap { ImageId = imageId, Width = 1, Height = 1, Sky = [255], Vegetation = [0], Rock = [0] };
    }

    public int Disposals
    {
        get; private set;
    }

    public void Dispose()
    {
        Disposals++;
    }
}
