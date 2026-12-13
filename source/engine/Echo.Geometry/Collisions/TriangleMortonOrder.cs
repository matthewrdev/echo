using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Geometry;

// Quantization only orders faces. Collision bounds always use the original doubles.
internal static class TriangleMortonOrder
{
    public static void Sort(ITriangleGeometrySource source, IList<int> order, IList<int> temporary,
        V3 minimum, V3 maximum, WorkBuffers? work, CancellationToken cancellation)
    {
        using var keyBuffer = work == null ? new PooledBuffer<int>(order.Count) : null;
        IList<int> keys = work?.Filled(order.Count, 0, new IntRecordCodec(), cancellation) ?? keyBuffer!;
        var extent = maximum - minimum;
        var scale = new V3(Scale(extent.X), Scale(extent.Y), Scale(extent.Z));
        for (var face = 0; face < order.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = source.Read(face)!.Value;
            var centre = (triangle.A + triangle.B + triangle.C) / 3 - minimum;
            keys[face] = Spread(centre.X * scale.X) | (Spread(centre.Y * scale.Y) << 1) | (Spread(centre.Z * scale.Z) << 2);
        }

        // Reuse the face-to-leaf array until the tree assigns leaf slots.
        const int DigitBits = 15;
        using var buckets = new PooledBuffer<int>(1 << DigitBits);
        Pass(order, temporary, keys, buckets.Span, 0, cancellation);
        Pass(temporary, order, keys, buckets.Span, DigitBits, cancellation);
    }

    private static double Scale(double extent) => extent > 0 ? 1024 / extent : 0;

    private static int Spread(double coordinate)
    {
        var value = (int)Math.Clamp(coordinate, 0, 1023);
        value = (value | (value << 16)) & 0x030000ff;
        value = (value | (value << 8)) & 0x0300f00f;
        value = (value | (value << 4)) & 0x030c30c3;
        return (value | (value << 2)) & 0x09249249;
    }

    private static void Pass(IList<int> input, IList<int> output, IList<int> keys, Span<int> offsets,
        int shift, CancellationToken cancellation)
    {
        offsets.Clear();
        for (var index = 0; index < input.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            offsets[(keys[input[index]] >> shift) & (offsets.Length - 1)]++;
        }

        var next = 0;
        for (var bucket = 0; bucket < offsets.Length; bucket++)
        {
            var count = offsets[bucket];
            offsets[bucket] = next;
            next += count;
        }

        for (var index = 0; index < input.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = input[index];
            var digit = (keys[face] >> shift) & (offsets.Length - 1);
            output[offsets[digit]++] = face;
        }
    }
}
