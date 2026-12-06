using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Storage;

namespace Echo.Infrastructure;

public sealed class FileOperations : IFileOperations
{
    private readonly IJsonCodec jsonCodec;
    private readonly IBulkArtifactStore bulk;
    private readonly IArtifactWriteObserver writes;
    private readonly IAtomicFileWriter atomic;

    public FileOperations(IJsonCodec jsonCodec, IBulkArtifactStore bulk, IArtifactWriteObserver writes, IAtomicFileWriter atomic)
    {
        this.jsonCodec = jsonCodec;
        this.bulk = bulk;
        this.writes = writes;
        this.atomic = atomic;
    }

    public string HashFile(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            int count;
            while ((count = stream.Read(buffer)) > 0)
            {
                hash.AppendData(buffer.AsSpan(0, count));
            }

            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public string Hash(object value)
    {
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        JsonSerializer.Serialize(stream, value, jsonCodec.Options);
        stream.FlushFinalBlock();
        return Convert.ToHexStringLower(hash.Hash!);
    }

    public string HashGenerated<T>(T value)
    {
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        jsonCodec.WriteGenerated(stream, value);
        stream.FlushFinalBlock();
        return Convert.ToHexStringLower(hash.Hash!);
    }

    public void AtomicData<T>(string path, T value, CancellationToken cancellation = default)
    {
        if (bulk.CanStore(value))
        {
            bulk.Write(path, value, cancellation);
        }
        else
        {
            AtomicWrite(path, stream => jsonCodec.Write(stream, value));
        }
    }

    public void AtomicJson<T>(string path, T value)
    {
        if (value is FeatureSet or ImagePair)
        {
            bulk.Write(path, value);
            return;
        }

        AtomicWrite(path, stream => jsonCodec.Write(stream, value));
    }

    public void CopyVerified(string source, string destination, string checksum)
    {
        if (OperatingSystem.IsMacOS() && MacFileClone.Copy(source, destination, 0) == 0)
        {
            using var cloned = new FileStream(destination, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            cloned.Flush(true);
            writes.Record(destination, checksum);
            return;
        }

        var copied = AtomicWrite(destination, stream =>
        {
            using var input = File.OpenRead(source);
            input.CopyTo(stream);
        });
        if (copied != checksum)
        {
            File.Delete(destination);
            throw new IOException($"Verified artifact changed while copying {source}.");
        }
    }

    public void AtomicBytes(string path, byte[] bytes) => AtomicWrite(path, stream => stream.Write(bytes));

    public string? AtomicWrite(string path, Action<Stream> write) => atomic.AtomicWrite(path, write);

    // Replaceable UI state must be visible atomically, but need not force the
    // device to persist it. Artifacts and recovery journals remain durable.
    public void AtomicSnapshot(string path, Action<Stream> write) => atomic.AtomicWrite(path, write, durable: false);
}
