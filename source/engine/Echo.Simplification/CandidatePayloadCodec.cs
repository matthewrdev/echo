using System.Buffers.Binary;
using Echo.Geometry;
using Echo.Storage.Records;

namespace Echo.Simplification;

internal sealed class CandidatePayloadCodec : RecordCodec<CandidatePayload>
{
    public override int Size => 40;

    public override CandidatePayload Decode(ReadOnlySpan<byte> bytes)
    {
        var position = new V3(BinaryPrimitives.ReadDoubleLittleEndian(bytes[8..]),
            BinaryPrimitives.ReadDoubleLittleEndian(bytes[16..]), BinaryPrimitives.ReadDoubleLittleEndian(bytes[24..]));
        return new CandidatePayload(BinaryPrimitives.ReadInt32LittleEndian(bytes),
            BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]), position, BinaryPrimitives.ReadDoubleLittleEndian(bytes[32..]));
    }

    public override void Encode(CandidatePayload value, Span<byte> bytes)
    {
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value.RevisionA);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[4..], value.RevisionB);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes[8..], value.Position.X);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes[16..], value.Position.Y);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes[24..], value.Position.Z);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes[32..], value.Error);
    }
}
