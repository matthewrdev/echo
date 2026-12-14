using Echo.Models;

namespace Echo.SceneSemantics;

public interface ISemanticMapCache
{
    SemanticMap? Read(SemanticCacheKey key, string imageId, CancellationToken cancellation);
    void Store(SemanticCacheKey key, SemanticMap map, CancellationToken cancellation);
}
