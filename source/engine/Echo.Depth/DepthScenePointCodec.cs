using System.Buffers.Binary;
using Echo.Geometry;
using Echo.Storage.Records;

namespace Echo.Depth;

internal sealed class DepthScenePointCodec : RecordCodec<DepthScenePoint>
{
    public override int Size => 32;

    public override DepthScenePoint Decode(ReadOnlySpan<byte> bytes) => new(
        new V3(BinaryPrimitives.ReadDoubleLittleEndian(bytes),
            BinaryPrimitives.ReadDoubleLittleEndian(bytes[8..]), BinaryPrimitives.ReadDoubleLittleEndian(bytes[16..])),
        BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]), BinaryPrimitives.ReadInt32LittleEndian(bytes[28..]));

    public override void Encode(DepthScenePoint value, Span<byte> bytes)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(bytes, value.Position.X);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes[8..], value.Position.Y);
        BinaryPrimitives.WriteDoubleLittleEndian(bytes[16..], value.Position.Z);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[24..], value.ImageA);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[28..], value.ImageB);
    }
}
