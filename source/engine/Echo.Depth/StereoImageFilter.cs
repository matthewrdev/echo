using System.Buffers;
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
                        var low = Vector128<double>.Zero;
                        var high = Vector128<double>.Zero;
                        for (var row = 0; row < kernel.Length; row++)
                        {
                            var values = Vector128.LoadUnsafe(ref buffer[rows[row] + x]);
                            var weight = Vector128.Create(kernel[row]);
                            low = Vector128.Add(low, Vector128.Multiply(Vector128.WidenLower(values), weight));
                            high = Vector128.Add(high, Vector128.Multiply(Vector128.WidenUpper(values), weight));
                        }

                        Vector128.Narrow(low, high).CopyTo(destination[x..]);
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
                var low = Vector128<double>.Zero;
                var high = Vector128<double>.Zero;
                for (var index = 0; index < kernel.Length; index++)
                {
                    var values = Vector128.Create(source.Slice(x + index - 3, 4));
                    var weight = Vector128.Create(kernel[index]);
                    low = Vector128.Add(low, Vector128.Multiply(Vector128.WidenLower(values), weight));
                    high = Vector128.Add(high, Vector128.Multiply(Vector128.WidenUpper(values), weight));
                }

                Vector128.Narrow(low, high).CopyTo(destination[x..]);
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
