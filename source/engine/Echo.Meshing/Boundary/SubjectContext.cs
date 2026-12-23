namespace Echo.Meshing.Boundary;

// Separable squared Euclidean distance to the subject in lattice units.
// Only distances inside the requested band matter, so each line search
// is bounded by the radius, independent of the length of a traverse.
internal static class SubjectContext
{
    public static void Expand(float[] scores, int width, int height, int depth, double radius, CancellationToken cancellation)
    {
        var distance = new float[scores.Length];
        for (var i = 0; i < scores.Length; i++)
        {
            distance[i] = scores[i] >= .32f ? 0 : float.PositiveInfinity;
        }

        var range = (int)Math.Ceiling(radius);
        var line = new float[Math.Max(width, Math.Max(height, depth))];
        for (var z = 0; z < depth; z++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var y = 0; y < height; y++)
            {
                Transform(distance, line, width * (y + height * z), 1, width, range);
            }

            for (var x = 0; x < width; x++)
            {
                Transform(distance, line, x + width * height * z, width, height, range);
            }
        }

        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                Transform(distance, line, x + width * y, width * height, depth, range);
            }
        }

        for (var i = 0; i < scores.Length; i++)
        {
            var coverage = Math.Clamp(radius + .5 - Math.Sqrt(distance[i]), 0, 1);
            scores[i] = Math.Max(scores[i], .64f * (float)coverage);
        }
    }

    private static void Transform(float[] distance, float[] line, int start, int stride, int count, int range)
    {
        for (var i = 0; i < count; i++)
        {
            line[i] = distance[start + i * stride];
        }

        for (var i = 0; i < count; i++)
        {
            var best = line[i];
            var end = Math.Min(count - 1, i + range);
            for (var j = Math.Max(0, i - range); j <= end; j++)
            {
                best = Math.Min(best, line[j] + (j - i) * (j - i));
            }

            distance[start + i * stride] = best;
        }
    }
}
