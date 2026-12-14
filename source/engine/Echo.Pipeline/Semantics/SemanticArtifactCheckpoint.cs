using Echo.Models;

namespace Echo.Pipeline.Semantics;

public sealed class SemanticArtifactCheckpoint
{
    public required string Unit
    {
        get; init;
    }
    public required SemanticMap Map
    {
        get; init;
    }
    public required SemanticMapSource Source
    {
        get; init;
    }
}
