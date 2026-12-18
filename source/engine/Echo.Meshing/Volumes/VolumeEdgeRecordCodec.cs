using System.Buffers.Binary;
using Echo.Storage.Records;
using Echo.Storage;

namespace Echo.Meshing.Volumes;

internal sealed class VolumeEdgeRecordCodec : RecordCodec<VolumeEdge>
{
    private readonly GridRecordCodec grid = new();
    public override int Size => 16;
    public override VolumeEdge Decode(ReadOnlySpan<byte> bytes) => new(grid.Decode(bytes), BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]));
    public override void Encode(VolumeEdge value, Span<byte> bytes)
    {
        grid.Encode(value.Start, bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[12..], value.Direction);
    }
}
