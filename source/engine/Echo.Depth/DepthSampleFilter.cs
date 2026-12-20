using System.Buffers;
using Echo.Models;

namespace Echo.Depth;

internal static class DepthSampleFilter
{
    // Apply and the Metal filter require four samples in a 3x3 window.
    // On the second pass only three can be in the unsearched row. A surviving
    // pixel in this row needs a match above or below within one column. Look
    // two columns out because this pixel can also shift its neighbour's median.
    // A surviving pixel in either completed row is itself such a match.
    internal static bool CanContribute(float[] depth, int width, int index)
    {
        for (var offset = -2; offset <= 2; offset++)
        {
            if (depth[index - width + offset] > 0 || depth[index + width + offset] > 0)
            {
                return true;
            }
        }

        return false;
    }

    // A candidate P can contribute only to a surviving centre C. If C is
    // in this row, one of its four supporters A must be in a completed row.
    // Otherwise use A = C. Both P and A are within 5% of C, so P/A lies
    // between .95/1.05 and 1.05/.95. Round outwards for float filtering.
    internal static int? SupportWindowStart(float[] depth, int width, int index, ReadOnlySpan<double> planes)
    {
        const int size = DepthSearchSample.SupportWindowSize;
        if (planes.Length < 2 * size || planes.Length % size != 0)
        {
            return null;
        }

        var minimum = float.PositiveInfinity;
        var maximum = 0f;
        for (var dy = -1; dy <= 1; dy += 2)
        {
            var row = index + dy * width;
            for (var offset = -2; offset <= 2; offset++)
            {
                var anchor = depth[row + offset];
                if (anchor > 0)
                {
                    minimum = Math.Min(minimum, anchor);
                    maximum = Math.Max(maximum, anchor);
                }
            }
        }

        if (maximum == 0)
        {
            return null;
        }

        // Include a plane bracketing each end. Sub-plane interpolation
        // can move the winner by at most half a step in inverse depth.
        // Even starts keep the CPU's original SIMD pairs together.
        var position = planes.BinarySearch(minimum * .90);
        var first = (position < 0 ? ~position : position) - 1;
        var start = Math.Clamp(first, 0, planes.Length - size) & ~1;
        var end = start + size;
        return end == planes.Length || planes[end - 1] >= maximum * 1.11 ? start : null;
    }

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
