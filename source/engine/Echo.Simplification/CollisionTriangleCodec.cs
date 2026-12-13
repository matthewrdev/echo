using Echo.Geometry;
using Echo.Storage.Records;

namespace Echo.Simplification;

internal sealed class CollisionTriangleCodec : RecordCodec<TriangleGeometry>
{
    private readonly PositionRecordCodec positions = new();

    public override int Size => 72;

    public override TriangleGeometry Decode(ReadOnlySpan<byte> bytes)
        => new(positions.Decode(bytes), positions.Decode(bytes[24..]), positions.Decode(bytes[48..]));

    public override void Encode(TriangleGeometry value, Span<byte> bytes)
    {
        positions.Encode(value.A, bytes);
        positions.Encode(value.B, bytes[24..]);
        positions.Encode(value.C, bytes[48..]);
    }
}
