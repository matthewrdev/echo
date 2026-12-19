using System.Buffers;
using Echo.Models;

namespace Echo.Depth;

internal static class DepthSampleFilter
{
    internal static int Apply(DepthMap result, CancellationToken cancellation)
    {
        var width = result.Width;
        var height = result.Height;
        // Reject isolated samples and stabilise supported local patches without filling unseen pixels.
        var rawDepth = ArrayPool<float>.Shared.Rent(result.Depth.Length);
        var retained = 0;
        try
        {
            result.Depth.AsSpan().CopyTo(rawDepth);
            Span<float> support = stackalloc float[9];
            for (var y = 1; y < height - 1; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var x = 1; x < width - 1; x++)
                {
                    var index = y * width + x;
                    var depth = rawDepth[index];
                    if (depth <= 0)
                    {
                        continue;
                    }

                    var supportCount = 0;
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var other = rawDepth[(y + dy) * width + x + dx];
                            if (other > 0 && Math.Abs(other - depth) < depth * .05)
                            {
                                support[supportCount++] = other;
                            }
                        }
                    }

                    if (supportCount < 4)
                    {
                        result.Depth[index] = 0;
                        result.Confidence[index] = 0;
                    }
                    else
                    {
                        var neighbours = support[..supportCount];
                        neighbours.Sort();
                        result.Depth[index] = neighbours[supportCount / 2];
                        retained++;
                    }
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rawDepth);
        }

        return retained;
    }
}
