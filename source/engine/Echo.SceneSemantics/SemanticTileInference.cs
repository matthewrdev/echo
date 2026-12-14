using Echo.Models;
using Microsoft.ML.OnnxRuntime;

namespace Echo.SceneSemantics;

/// <summary>Per-photo bindings. The caller consumes the decoded tile before the next run overwrites it.</summary>
internal sealed class SemanticTileInference
{
    private readonly InferenceSession session;
    private readonly RunOptions options;
    private readonly CancellationToken cancellation;
    private readonly OrtValue[] inputs;
    private readonly OrtValue[] outputs;
    private readonly string[] inputNames = ["pixel_values"];
    private readonly string[] outputNames = ["logits"];
    private readonly SemanticMap tile;

    public SemanticTileInference(InferenceSession session, OrtValue input, OrtValue output, RunOptions options,
        CancellationToken cancellation, int width, int height)
    {
        this.session = session;
        this.options = options;
        this.cancellation = cancellation;
        inputs = [input];
        outputs = [output];
        var cells = checked(width * height);
        tile = new SemanticMap
        {
            Width = width,
            Height = height,
            Vegetation = new byte[cells],
            Rock = new byte[cells],
            Sky = new byte[cells]
        };
    }

    public Span<float> Input => inputs[0].GetTensorMutableDataAsSpan<float>();

    public void Run()
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            session.Run(options, inputNames, inputs, outputNames, outputs);
        }
        catch (OnnxRuntimeException) when (cancellation.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellation);
        }

        cancellation.ThrowIfCancellationRequested();
    }

    public SemanticMap Decode()
    {
        SemanticProbabilities.DecodeInto(tile, outputs[0].GetTensorDataAsSpan<float>());
        return tile;
    }
}
