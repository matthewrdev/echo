using System.Buffers.Binary;
using Echo.Storage.Records;

namespace Echo.Meshing.Repair;

internal sealed class RepairEdgeRecordCodec : RecordCodec<RepairEdge>
{
    public override int Size => 12;

    public override RepairEdge Decode(ReadOnlySpan<byte> bytes) => new(
        BinaryPrimitives.ReadInt32LittleEndian(bytes),
        BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]),
        BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]));

    public override void Encode(RepairEdge value, Span<byte> bytes)
    {
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value.From);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[4..], value.Count);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[8..], value.Halfedge);
    }
}
