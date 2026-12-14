namespace Echo.SceneSemantics;

public sealed record SemanticCacheKey
{
    internal SemanticCacheKey(string digest)
    {
        Digest = digest;
    }

    public string Digest
    {
        get;
    }
}
