using Echo.SceneSemantics;

namespace Echo.Pipeline.Semantics;

/// <summary>Owns the optional model session until the first cache miss or run disposal.</summary>
internal sealed class SemanticSessionPreparation : IDisposable
{
    private Task<ISceneSegmentationSession?>? pending;

    public void Start(Func<ISceneSegmentationSession?> prepare)
    {
        if (pending != null)
        {
            throw new InvalidOperationException("Classification setup is already in progress.");
        }

        pending = Task.Run(prepare);
    }

    public ISceneSegmentationSession? Take()
    {
        var task = Interlocked.Exchange(ref pending, null);
        return task?.GetAwaiter().GetResult();
    }

    public void Dispose() => Take()?.Dispose();
}
