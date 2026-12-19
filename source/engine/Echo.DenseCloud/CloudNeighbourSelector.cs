using Echo.Geometry;

namespace Echo.DenseCloud;

internal static class CloudNeighbourSelector
{
    public static DepthView[] Select(DepthView[] views, int imageIndex, int limit)
    {
        var count = Math.Min(limit, Math.Max(0, views.Length - 1));
        var result = new DepthView[count];
        var distances = new double[count];
        var filled = 0;
        for (var candidate = 0; candidate < views.Length; candidate++)
        {
            if (candidate == imageIndex)
            {
                continue;
            }

            var distance = (views[candidate].Centre - views[imageIndex].Centre).Length;
            var position = filled;
            while (position > 0 && distance.CompareTo(distances[position - 1]) < 0)
            {
                position--;
            }

            if (position >= count)
            {
                continue;
            }

            for (var move = Math.Min(filled, count - 1); move > position; move--)
            {
                distances[move] = distances[move - 1];
                result[move] = result[move - 1];
            }

            distances[position] = distance;
            result[position] = views[candidate];
            filled = Math.Min(count, filled + 1);
        }

        return result;
    }
}
