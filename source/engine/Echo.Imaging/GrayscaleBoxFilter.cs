using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using SkiaSharp;

namespace Echo.Imaging;

internal static class GrayscaleBoxFilter
{
    public static void Resize(ReadOnlySpan<SKColor> pixels, int width, int height, int[] columns,
        int rows, bool swap, Span<float> output)
    {
        var bytes = MemoryMarshal.AsBytes(pixels);
        var stride = checked(width * 4);
        var buffer = ArrayPool<ushort>.Shared.Rent(stride);
        try
        {
            var sums = buffer.AsSpan(0, stride);
            for (var y = 0; y < rows; y++)
            {
                var top = (int)(y * (long)height / rows);
                var bottom = (int)((y + 1L) * height / rows);
                SumColumns(bytes.Slice(top * stride, (bottom - top) * stride), sums);
                var row = output.Slice(y * (columns.Length - 1), columns.Length - 1);
                for (var x = 0; x < row.Length; x++)
                {
                    var start = columns[x];
                    var end = columns[x + 1];
                    var count = (end - start) * (bottom - top);
                    long red = 0;
                    long green = 0;
                    long blue = 0;
                    for (var i = start * 4; i < end * 4; i += 4)
                    {
                        blue += sums[i];
                        green += sums[i + 1];
                        red += sums[i + 2];
                    }

                    // Preserve the integer channel averages before weighting.
                    var r = (byte)((swap ? blue : red) / count);
                    var g = (byte)(green / count);
                    var b = (byte)((swap ? red : blue) / count);
                    row[x] = (.299f * r + .587f * g + .114f * b) / 255;
                }
            }
        }
        finally
        {
            ArrayPool<ushort>.Shared.Return(buffer);
        }
    }

    private static void SumColumns(ReadOnlySpan<byte> bytes, Span<ushort> sums)
    {
        var column = 0;
        for (; column <= sums.Length - 16; column += 16)
        {
            var low = Vector128<ushort>.Zero;
            var high = Vector128<ushort>.Zero;
            for (var index = column; index < bytes.Length; index += sums.Length)
            {
                var values = Vector128.LoadUnsafe(in bytes[index]);
                low += Vector128.WidenLower(values);
                high += Vector128.WidenUpper(values);
            }

            low.CopyTo(sums[column..]);
            high.CopyTo(sums[(column + 8)..]);
        }

        for (; column < sums.Length; column++)
        {
            var sum = 0;
            for (var index = column; index < bytes.Length; index += sums.Length)
            {
                sum += bytes[index];
            }

            sums[column] = (ushort)sum;
        }
    }
}
