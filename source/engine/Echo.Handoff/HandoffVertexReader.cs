using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Echo.Models;

namespace Echo.Handoff;

// Read a bounded sample from committed Echo PLY files, without loading a full mesh or point cloud.
public sealed class HandoffVertexReader : IHandoffVertexReader
{
    private const int blockSize = 32;
    private const int maximumBlocks = 128;

    public List<double[]> Read(string path, string stage, CancellationToken cancellation)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.RandomAccess);
        Span<byte> header = stackalloc byte[512];
        var length = (int)Math.Min(header.Length, input.Length);
        input.ReadExactly(header[..length]);
        var end = header[..length].IndexOf("end_header\n"u8);
        if (end < 0)
        {
            throw new EchoException("Incomplete preview header.", 6);
        }

        var count = VertexCount(Encoding.ASCII.GetString(header[..end]), stage);
        var start = end + "end_header\n"u8.Length;
        var stride = stage == "cloud" ? 23 : 12;
        if (count > (input.Length - start) / stride)
        {
            throw new EchoException("Incomplete preview vertices.", 6);
        }

        var blocks = Math.Min(maximumBlocks, (int)(((long)count + blockSize - 1) / blockSize));
        var result = new List<double[]>(blocks * blockSize);
        Span<byte> buffer = stackalloc byte[blockSize * stride];
        for (var block = 0; block < blocks; block++)
        {
            cancellation.ThrowIfCancellationRequested();
            var first = (long)block * count / blocks;
            var available = (long)(block + 1) * count / blocks - first;
            var take = (int)Math.Min(blockSize, available);
            input.Position = start + first * stride;
            input.ReadExactly(buffer[..(take * stride)]);
            for (var index = 0; index < take; index++)
            {
                var vertex = buffer[(index * stride)..];
                var x = BinaryPrimitives.ReadSingleLittleEndian(vertex);
                var y = BinaryPrimitives.ReadSingleLittleEndian(vertex[4..]);
                var z = BinaryPrimitives.ReadSingleLittleEndian(vertex[8..]);
                var valid = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z))) < 1e10;
                if (valid)
                {
                    result.Add([x, y, z]);
                }
            }
        }

        return result;
    }

    private int VertexCount(string header, string stage)
    {
        const string prefix = "ply\nformat binary_little_endian 1.0\nelement vertex ";
        const string coordinates = "property float x\nproperty float y\nproperty float z\n";
        const string colours = "property uchar red\nproperty uchar green\nproperty uchar blue\nproperty int view\nproperty float confidence\n";
        if (!header.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new EchoException("Unsupported preview format.", 6);
        }

        var end = header.IndexOf('\n', prefix.Length);
        if (end < 0 || !int.TryParse(header.AsSpan(prefix.Length, end - prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
        {
            throw new EchoException("Invalid preview vertex count.", 6);
        }

        var layout = header[(end + 1)..];
        var expected = stage switch
        {
            "cloud" => layout == coordinates + colours,
            "alignment" => layout == coordinates,
            "mesh" => layout.StartsWith(coordinates + "element face ", StringComparison.Ordinal),
            _ => false
        };
        if (!expected)
        {
            throw new EchoException("Unsupported preview layout.", 6);
        }

        return count;
    }
}
