using System.Buffers;

namespace Echo.Depth;

internal static class AcceptedDepthRange
{
    public static DepthSearchRange? Measure(ReadOnlySpan<float> depths, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var buffer = ArrayPool<float>.Shared.Rent(depths.Length);
        try
        {
            var count = 0;
            var minimum = float.PositiveInfinity;
            var maximum = float.NegativeInfinity;
            for (var index = 0; index < depths.Length; index++)
            {
                if (index % 65536 == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                var value = depths[index];
                if (float.IsFinite(value) && value > 0)
                {
                    buffer[count++] = value;
                    minimum = Math.Min(minimum, value);
                    maximum = Math.Max(maximum, value);
                }
            }

            if (count == 0)
            {
                return null;
            }

            var median = Select(buffer.AsSpan(0, count), count / 2, cancellation);
            return new DepthSearchRange(minimum, maximum, median, count, "accepted depth");
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer);
        }
    }

    private static float Select(Span<float> values, int target, CancellationToken cancellation)
    {
        var left = 0;
        var right = values.Length - 1;
        // Bound pathological partitions; equal values are consumed in one pass.
        var remaining = 2 * (int)Math.Log2(Math.Max(2, values.Length));
        while (left < right)
        {
            cancellation.ThrowIfCancellationRequested();
            if (remaining-- == 0)
            {
                values.Slice(left, right - left + 1).Sort();
                return values[target];
            }

            var pivot = values[left + (right - left) / 2];
            var low = left;
            var high = right;
            var index = left;
            while (index <= high)
            {
                if (values[index] < pivot)
                {
                    Swap(values, low++, index++);
                }
                else if (values[index] > pivot)
                {
                    Swap(values, index, high--);
                }
                else
                {
                    index++;
                }
            }

            if (target < low)
            {
                right = low - 1;
            }
            else if (target > high)
            {
                left = high + 1;
            }
            else
            {
                return values[target];
            }
        }

        return values[target];
    }

    private static void Swap(Span<float> values, int first, int second)
    {
        var value = values[first];
        values[first] = values[second];
        values[second] = value;
    }
}
