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
        // Keep a margin on either side of the downstream 80% confidence threshold.
        const float low = .05f;
        const float high = .95f;
        var confidentPositive = plane[top * width + left] >= high;
        for (var y = 0; y < edge; y++)
        {
            var row = plane.Slice((top + y) * width + left, edge);
            foreach (var value in row)
            {
                if (confidentPositive ? value < high : value > low)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
