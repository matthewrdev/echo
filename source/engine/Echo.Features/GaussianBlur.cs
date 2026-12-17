using System.Buffers;
using System.Numerics;
using Echo.Compute;

namespace Echo.Features;

public static class GaussianBlur
{
    /// <summary>Writes a separable Gaussian blur with clamped borders, using the optional compute session when eligible.</summary>
    public static void Apply(ReadOnlySpan<float> source, Span<float> destination, int width, int height, double sigma, CancellationToken cancellation, IComputeSession? acceleration = null)
    {
        if (acceleration != null && source.Length >= 16384)
        {
            GaussianCompute.Apply(acceleration, source, destination, width, height, sigma, cancellation);
            return;
        }

        var radius = (int)Math.Ceiling(4 * sigma);
        Span<double> kernel = stackalloc double[2 * radius + 1];
        double total = 0;
        for (var offset = -radius; offset <= radius; offset++)
        {
            var weight = Math.Exp(-offset * offset / (2 * sigma * sigma));
            kernel[offset + radius] = weight;
            total += weight;
        }

        for (var index = 0; index < kernel.Length; index++)
        {
            kernel[index] /= total;
        }

        var buffer = ArrayPool<float>.Shared.Rent(width * height);
        try
        {
            var intermediate = buffer.AsSpan(0, width * height);
            var interiorStart = Math.Min(radius, width);
            var interiorEnd = Math.Max(interiorStart, width - radius);
            for (var y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                var row = y * width;
                for (var x = 0; x < interiorStart; x++)
                {
                    double value = 0;
                    for (var offset = -radius; offset <= radius; offset++)
                    {
                        value += source[row + Math.Clamp(x + offset, 0, width - 1)] * kernel[offset + radius];
                    }

                    intermediate[row + x] = (float)value;
                }

                var horizontal = interiorStart;
                if (Vector.IsHardwareAccelerated)
                {
                    for (; horizontal <= interiorEnd - Vector<float>.Count; horizontal += Vector<float>.Count)
                    {
                        var low = Vector<double>.Zero;
                        var high = Vector<double>.Zero;
                        for (var tap = 0; tap < kernel.Length; tap++)
                        {
                            Accumulate(source[(row + horizontal - radius + tap)..], kernel[tap], ref low, ref high);
                        }

                        Vector.Narrow(low, high).CopyTo(intermediate[(row + horizontal)..]);
                    }
                }

                for (var x = horizontal; x < interiorEnd; x++)
                {
                    double value = 0;
                    for (var offset = -radius; offset <= radius; offset++)
                    {
                        value += source[row + x + offset] * kernel[offset + radius];
                    }

                    intermediate[row + x] = (float)value;
                }

                for (var x = interiorEnd; x < width; x++)
                {
                    double value = 0;
                    for (var offset = -radius; offset <= radius; offset++)
                    {
                        value += source[row + Math.Clamp(x + offset, 0, width - 1)] * kernel[offset + radius];
                    }

                    intermediate[row + x] = (float)value;
                }
            }

            Span<int> rows = stackalloc int[kernel.Length];
            for (var y = 0; y < height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                // Every pixel in this row uses the same source rows. Resolve border
                // clamping once, retaining the original tap and accumulation order.
                for (var offset = -radius; offset <= radius; offset++)
                {
                    rows[offset + radius] = Math.Clamp(y + offset, 0, height - 1) * width;
                }

                var vertical = 0;
                if (Vector.IsHardwareAccelerated)
                {
                    for (; vertical <= width - Vector<float>.Count; vertical += Vector<float>.Count)
                    {
                        var low = Vector<double>.Zero;
                        var high = Vector<double>.Zero;
                        for (var tap = 0; tap < kernel.Length; tap++)
                        {
                            Accumulate(intermediate[(rows[tap] + vertical)..], kernel[tap], ref low, ref high);
                        }

                        Vector.Narrow(low, high).CopyTo(destination[(y * width + vertical)..]);
                    }
                }

                for (var x = vertical; x < width; x++)
                {
                    double value = 0;
                    for (var offset = -radius; offset <= radius; offset++)
                    {
                        value += intermediate[rows[offset + radius] + x] * kernel[offset + radius];
                    }

                    destination[y * width + x] = (float)value;
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer);
        }
    }

    // Each lane is an independent pixel. Widen before multiplying so that
    // every tap and the final float conversion match the scalar filter.
    private static void Accumulate(ReadOnlySpan<float> pixels, double weight, ref Vector<double> low, ref Vector<double> high)
    {
        Vector.Widen(new Vector<float>(pixels), out var first, out var second);
        low += first * weight;
        high += second * weight;
    }
}
