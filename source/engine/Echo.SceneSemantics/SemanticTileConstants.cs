namespace Echo.SceneSemantics;

/// <summary>Fixed geometry of tiled scene segmentation.</summary>
public sealed class SemanticTileConstants
{
    /// <summary>Edge of the square model input; static CoreML shapes depend on it.</summary>
    public const int TileSize = 512;

    /// <summary>Tile step, leaving 64 input pixels of overlap to blend.</summary>
    public const int TileStride = 448;

    /// <summary>Fixed long edge of the aspect-preserving resize, used when no segmentation ratio is set.</summary>
    public const int TargetLongEdge = 1280;

    /// <summary>Resized edges and tile origins align to the model's output cells.</summary>
    public const int Alignment = 4;

    // Refine on either side of the downstream 80% confidence threshold.
    internal const float ConfidentNegative = .05f;
    internal const float ConfidentPositive = .95f;

    private SemanticTileConstants()
    {
    }
}
