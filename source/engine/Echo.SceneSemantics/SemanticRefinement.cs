namespace Echo.SceneSemantics;

/// <summary>Refine uncertain or mixed tiles, including transitions between confident labels.</summary>
public static class SemanticRefinement
{
    public static bool NeedsTile(SemanticProbabilityPlanes coarse, int left, int top, int edge, bool materials)
    {
        if (Mixed(coarse.Sky, coarse.Width, left, top, edge))
        {
            return true;
        }

        return materials && (Mixed(coarse.Rock, coarse.Width, left, top, edge)
            || Mixed(coarse.Vegetation, coarse.Width, left, top, edge));
    }

    private static bool Mixed(ReadOnlySpan<float> plane, int width, int left, int top, int edge)
    {
        var confidentPositive = plane[top * width + left] >= SemanticTileConstants.ConfidentPositive;
        for (var y = 0; y < edge; y++)
        {
            var row = plane.Slice((top + y) * width + left, edge);
            if (MixedRow(row, confidentPositive))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MixedRow(ReadOnlySpan<float> row, bool positive)
    {
        foreach (var value in row)
        {
            if (positive ? value < SemanticTileConstants.ConfidentPositive : value > SemanticTileConstants.ConfidentNegative)
            {
                return true;
            }
        }

        return false;
    }

    // Mark uncertain rows and both sides of hard transitions between confident labels.
    internal static void MarkSkyRows(SemanticProbabilityPlanes coarse, int left, int edge, Span<bool> rows)
    {
        for (var y = 0; y < coarse.Height; y++)
        {
            var offset = y * coarse.Width + left;
            var positive = coarse.Sky[offset] >= SemanticTileConstants.ConfidentPositive;
            rows[y] = MixedRow(coarse.Sky.AsSpan(offset, edge), positive);

            if (y > 0 && positive != (coarse.Sky[offset - coarse.Width] >= SemanticTileConstants.ConfidentPositive))
            {
                rows[y - 1] = true;
                rows[y] = true;
            }
        }
    }
}
