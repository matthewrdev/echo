using System.Buffers.Binary;
using Echo.Storage;
using Echo.Storage.Records;

namespace Echo.Simplification;

internal sealed class CandidateHeapEntryCodec : RecordCodec<CandidateHeapEntry>
{
    public override int Size => 12;

    public override CandidateHeapEntry Decode(ReadOnlySpan<byte> bytes)
        => new(BinaryPrimitives.ReadDoubleLittleEndian(bytes), BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]));

    public override void Encode(CandidateHeapEntry value, Span<byte> bytes)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(bytes, value.Priority);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[8..], value.Handle);
    }
}
