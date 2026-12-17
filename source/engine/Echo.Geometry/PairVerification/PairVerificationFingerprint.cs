using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Echo.Models;

namespace Echo.Geometry;

public static class PairVerificationFingerprint
{
    public static string Compute(ImagePair pair, double threshold, string implementation)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"fundamental-1:{pair.A}:{pair.B}:{implementation}"));
        Span<byte> buffer = stackalloc byte[4096];
        var row = buffer;
        BinaryPrimitives.WriteDoubleLittleEndian(row, threshold);
        BinaryPrimitives.WriteInt32LittleEndian(row[8..], pair.Matches.Count);
        var used = 12;
        foreach (var match in pair.Matches)
        {
            if (used + 24 > buffer.Length)
            {
                hash.AppendData(buffer[..used]);
                used = 0;
            }

            row = buffer[used..];
            BinaryPrimitives.WriteDoubleLittleEndian(row, match.Score);
            BinaryPrimitives.WriteInt32LittleEndian(row[8..], match.Manual ? 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(row[12..], match.GeometricInlier.HasValue ? match.GeometricInlier.Value ? 2 : 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(row[16..], match.A.Length);
            BinaryPrimitives.WriteInt32LittleEndian(row[20..], match.B.Length);
            used += 24;
            foreach (var value in match.A)
            {
                Append(buffer, ref used, hash, value);
            }

            foreach (var value in match.B)
            {
                Append(buffer, ref used, hash, value);
            }
        }

        hash.AppendData(buffer[..used]);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void Append(Span<byte> buffer, ref int used, IncrementalHash hash, double value)
    {
        if (used + 8 > buffer.Length)
        {
            hash.AppendData(buffer[..used]);
            used = 0;
        }

        BinaryPrimitives.WriteDoubleLittleEndian(buffer[used..], value);
        used += 8;
    }
}
