namespace Echo.SceneSemantics;

/// <summary>Plans overlapping fixed-size inference tiles over a photograph resized for segmentation.</summary>
public static class SemanticTileLayout
{
    /// <summary>
    /// Returns the segmentation size for a photograph. The aspect ratio is kept, the long edge
    /// targets <see cref="SemanticTileConstants.TargetLongEdge"/>, and both edges fit at least one whole tile.
    /// </summary>
    public static SemanticImageSize Resolve(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Photograph dimensions must be positive.");
        }

        var scale = (double)SemanticTileConstants.TargetLongEdge / Math.Max(width, height);
        scale = Math.Max(scale, (double)SemanticTileConstants.TileSize / Math.Min(width, height));
        var scaledWidth = Align(Math.Max(SemanticTileConstants.TileSize, width * scale));
        var scaledHeight = Align(Math.Max(SemanticTileConstants.TileSize, height * scale));
        return new SemanticImageSize(scaledWidth, scaledHeight);
    }

    /// <summary>Returns aligned tile origins that cover the whole length, the last tile ending at the edge.</summary>
    public static IReadOnlyList<int> Origins(int length)
    {
        if (length < SemanticTileConstants.TileSize || length % SemanticTileConstants.Alignment != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "The length must be aligned and fit one tile.");
        }

        var origins = new List<int>();
        var last = length - SemanticTileConstants.TileSize;
        for (var origin = 0; origin < last; origin += SemanticTileConstants.TileStride)
        {
            origins.Add(origin);
        }

        origins.Add(last);
        return origins;
    }

    private static int Align(double value)
    {
        return (int)Math.Round(value / SemanticTileConstants.Alignment) * SemanticTileConstants.Alignment;
    }
}
