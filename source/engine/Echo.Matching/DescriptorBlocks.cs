using System.Buffers;
using System.Numerics;

namespace Echo.Matching;

// Lanes represent independent candidates. Each lane squares in float, then
// accumulates in double in the original element order, including reversed lines.
internal sealed class DescriptorBlocks : IDisposable
{
    private readonly float[] values;
    private readonly int length;
    private readonly int count;

    internal DescriptorBlocks(int count, int length)
    {
        this.count = count;
        this.length = length;
        values = ArrayPool<float>.Shared.Rent(checked(count * length));
    }

    internal void Set(int index, ReadOnlySpan<float> descriptor)
    {
        var lanes = Vector<float>.Count;
        var lane = index % lanes;
        var start = (index - lane) * length + lane;
        for (var k = 0; k < length; k++)
        {
            values[start + k * lanes] = descriptor[k];
        }
    }

    public bool Contains(int index, int dimensions) => index < count && dimensions == length;

    public void Distances(ReadOnlySpan<float> left, int first, bool reverse, Span<double> distances)
    {
        var low = Vector<double>.Zero;
        var high = Vector<double>.Zero;
        var lanes = Vector<float>.Count;
        var offset = first * length;
        for (var i = 0; i < left.Length; i++)
        {
            var delta = new Vector<float>(left[i]) - new Vector<float>(values, offset + i * lanes);
            var squares = delta * delta;
            low += Vector.WidenLower(squares);
            high += Vector.WidenUpper(squares);
        }

        low.CopyTo(distances);
        high.CopyTo(distances[Vector<double>.Count..]);
        if (reverse)
        {
            low = Vector<double>.Zero;
            high = Vector<double>.Zero;
            for (var i = 0; i < left.Length; i++)
            {
                var delta = new Vector<float>(left[i]) - new Vector<float>(values, offset + (length - 1 - i) * lanes);
                var squares = delta * delta;
                low += Vector.WidenLower(squares);
                high += Vector.WidenUpper(squares);
            }

            for (var i = 0; i < Vector<double>.Count; i++)
            {
                distances[i] = Math.Min(distances[i], low[i]);
                var upper = i + Vector<double>.Count;
                distances[upper] = Math.Min(distances[upper], high[i]);
            }
        }
    }

    public void Dispose() => ArrayPool<float>.Shared.Return(values);
}
