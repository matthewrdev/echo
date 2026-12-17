using System.Buffers.Binary;

namespace Echo.Storage.Artifacts;

internal static class BinaryPayloadHeader
{
    public static void Write(Stream stream, int kind)
    {
        Span<byte> header = stackalloc byte[16];
        header.Clear();
        BinaryPrimitives.WriteInt32LittleEndian(header, 0x31424d45);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], kind);
        stream.Write(header);
    }
}
