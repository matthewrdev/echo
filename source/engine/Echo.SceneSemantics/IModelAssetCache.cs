namespace Echo.SceneSemantics;

public interface IModelAssetCache
{
    string? FindVerified(ModelAsset asset, CancellationToken cancellation);
    string EnsureAvailable(ModelAsset asset, string legacyDirectory, CancellationToken cancellation, Action<string>? progress = null);
}
