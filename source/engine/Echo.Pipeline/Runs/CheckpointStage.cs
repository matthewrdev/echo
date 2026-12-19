namespace Echo.Pipeline.Runs;

internal static class CheckpointStage
{
    public static string Owner(string stage) => stage switch
    {
        "feature-image" or "features-preview" => "features",
        "match-pair" or "matching-feature-image" or "matching-preview" => "matching",
        "semantic-image" or "semantics" or "cliff-depth-image" or "depth-image" or "depth-preview" => "depth",
        "alignment-preview" or "alignment-initial" or "alignment-guided-pair" => "alignment",
        "cloud-preview" => "cloud",
        "fusion-chunk" or "fusion-grid" => "fusion",
        "texture-layout" or "texture-tile" => "texture",
        "mesh-prepared" or "mesh-tile" or "cloud-semantics" => "mesh",
        _ => stage
    };
}
