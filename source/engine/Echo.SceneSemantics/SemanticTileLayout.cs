namespace Echo.SceneSemantics;

/// <summary>Plans overlapping fixed-size inference tiles over a photograph resized for segmentation.</summary>
public static class SemanticTileLayout
{
    /// <summary>
    /// Returns the segmentation size for a photograph. The aspect ratio is kept and both edges fit
    /// at least one whole tile. A divisor of N segments at 1:N of the photograph; 0 targets the
    /// fixed <see cref="SemanticTileConstants.TargetLongEdge"/>.
    /// </summary>
    public static SemanticImageSize Resolve(int width, int height, int divisor = 0)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Photograph dimensions must be positive.");
        }

        if (divisor < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(divisor), "The segmentation divisor must be 0 or positive.");
        }

        var scale = divisor == 0
            ? (double)SemanticTileConstants.TargetLongEdge / Math.Max(width, height)
            : 1d / divisor;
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

    internal static float EdgeWeight(int position, int length, bool startsAtImageEdge, bool endsAtImageEdge)
    {
        const int featherCells = 8;
        var fromStart = startsAtImageEdge ? featherCells : position + 1;
        var fromEnd = endsAtImageEdge ? featherCells : length - position;
        return Math.Min(featherCells, Math.Min(fromStart, fromEnd)) / (float)featherCells;
    }

    private static int Align(double value)
    {
        return (int)Math.Round(value / SemanticTileConstants.Alignment) * SemanticTileConstants.Alignment;
    }
}
