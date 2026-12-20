using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Echo.Depth;

internal static class StereoImageFilter
{
    /// <summary>Smooths grayscale pixels in place with a separable Gaussian and seven rolling scratch rows.</summary>
    public static void Apply(Span<float> pixels, int width, int height, CancellationToken cancellation)
    {
        // A subpixel Gaussian suppresses resampling noise before a wider stereo
        // patch is sampled. Seven rolling rows bound scratch space to O(width).
        Span<double> kernel = stackalloc double[7];
        double total = 0;
        for (var index = 0; index < kernel.Length; index++)
        {
            var distance = index - 3;
            kernel[index] = Math.Exp(-distance * distance / (2 * .7 * .7));
            total += kernel[index];
        }

        for (var index = 0; index < kernel.Length; index++)
        {
            kernel[index] /= total;
        }

        var buffer = ArrayPool<float>.Shared.Rent(checked(width * kernel.Length));
        Span<int> rows = stackalloc int[7];
        try
        {
            for (var row = 0; row < kernel.Length; row++)
            {
                Horizontal(pixels.Slice(Math.Clamp(row - 3, 0, height - 1) * width, width), buffer.AsSpan(row * width, width), kernel);
            }

            for (var y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                for (var row = 0; row < kernel.Length; row++)
                {
                    rows[row] = (y + row) % kernel.Length * width;
                }

                var destination = pixels.Slice(y * width, width);
                var x = 0;
                if (Vector128.IsHardwareAccelerated)
                {
                    for (; x <= width - 4; x += 4)
                    {
                        Convolve(kernel,
                            Vector128.LoadUnsafe(ref buffer[rows[0] + x]),
                            Vector128.LoadUnsafe(ref buffer[rows[1] + x]),
                            Vector128.LoadUnsafe(ref buffer[rows[2] + x]),
                            Vector128.LoadUnsafe(ref buffer[rows[3] + x]),
                            Vector128.LoadUnsafe(ref buffer[rows[4] + x]),
                            Vector128.LoadUnsafe(ref buffer[rows[5] + x]),
                            Vector128.LoadUnsafe(ref buffer[rows[6] + x])).CopyTo(destination[x..]);
                    }
                }

                for (; x < width; x++)
                {
                    double value = 0;
                    for (var row = 0; row < kernel.Length; row++)
                    {
                        value += buffer[rows[row] + x] * kernel[row];
                    }

                    destination[x] = (float)value;
                }

                if (y + 1 < height)
                {
                    Horizontal(pixels.Slice(Math.Min(y + 4, height - 1) * width, width), buffer.AsSpan(y % kernel.Length * width, width), kernel);
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer);
        }
    }

    private static void Horizontal(ReadOnlySpan<float> source, Span<float> destination, ReadOnlySpan<double> kernel)
    {
        var x = 0;
        for (; x < Math.Min(3, source.Length); x++)
        {
            destination[x] = Border(source, x, kernel);
        }

        if (Vector128.IsHardwareAccelerated)
        {
            for (; x <= source.Length - 7; x += 4)
            {
                Convolve(kernel,
                    Vector128.LoadUnsafe(in source[x - 3]),
                    Vector128.LoadUnsafe(in source[x - 2]),
                    Vector128.LoadUnsafe(in source[x - 1]),
                    Vector128.LoadUnsafe(in source[x]),
                    Vector128.LoadUnsafe(in source[x + 1]),
                    Vector128.LoadUnsafe(in source[x + 2]),
                    Vector128.LoadUnsafe(in source[x + 3])).CopyTo(destination[x..]);
            }
        }

        for (; x < source.Length - 3; x++)
        {
            double value = 0;
            for (var index = 0; index < kernel.Length; index++)
            {
                value += source[x + index - 3] * kernel[index];
            }

            destination[x] = (float)value;
        }

        for (; x < source.Length; x++)
        {
            destination[x] = Border(source, x, kernel);
        }
    }

    // Expose all seven taps to the JIT. Keep the two independent halves
    // in double precision and in the scalar filter's accumulation order.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> Convolve(ReadOnlySpan<double> kernel,
        Vector128<float> a, Vector128<float> b, Vector128<float> c, Vector128<float> d,
        Vector128<float> e, Vector128<float> f, Vector128<float> g)
    {
        var low = Vector128<double>.Zero;
        var high = Vector128<double>.Zero;
        Accumulate(a, kernel[0], ref low, ref high);
        Accumulate(b, kernel[1], ref low, ref high);
        Accumulate(c, kernel[2], ref low, ref high);
        Accumulate(d, kernel[3], ref low, ref high);
        Accumulate(e, kernel[4], ref low, ref high);
        Accumulate(f, kernel[5], ref low, ref high);
        Accumulate(g, kernel[6], ref low, ref high);
        return Vector128.Narrow(low, high);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Accumulate(Vector128<float> values, double weight, ref Vector128<double> low, ref Vector128<double> high)
    {
        low += Vector128.WidenLower(values) * weight;
        high += Vector128.WidenUpper(values) * weight;
    }

    private static float Border(ReadOnlySpan<float> source, int x, ReadOnlySpan<double> kernel)
    {
        double value = 0;
        for (var index = 0; index < kernel.Length; index++)
        {
            value += source[Math.Clamp(x + index - 3, 0, source.Length - 1)] * kernel[index];
        }

        return (float)value;
    }
}
