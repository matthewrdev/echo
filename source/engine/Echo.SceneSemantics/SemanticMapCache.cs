using System.Buffers.Binary;
using System.Security.Cryptography;
using Echo.Models;

namespace Echo.SceneSemantics;

/// <summary>Optional per-user cache. 256 independent buckets of eight entries bound payloads to 4 GiB.</summary>
public sealed class SemanticMapCache : ISemanticMapCache
{
    private const int MaximumCells = (2 * 1024 * 1024 - 40) / 3;
    private const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private readonly string directory;

    public SemanticMapCache()
    {
        var root = OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches")
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        directory = Path.Combine(root, "Echo", "semantic-maps");
    }

    public SemanticMapCache(string directory)
    {
        this.directory = directory;
    }

    public bool MayHaveEntries => Directory.Exists(directory);

    public SemanticMap? Read(SemanticCacheKey key, string imageId, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            var path = Path.Combine(directory, key.Digest[..2], key.Digest + ".map");
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            Span<byte> header = stackalloc byte[8];
            stream.ReadExactly(header);
            var width = BinaryPrimitives.ReadInt32LittleEndian(header);
            var height = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
            if (!Fits(width, height) || stream.Length != 40 + 3 * width * height)
            {
                return null;
            }

            var count = width * height;
            var map = new SemanticMap
            {
                ImageId = imageId,
                Width = width,
                Height = height,
                Vegetation = new byte[count],
                Rock = new byte[count],
                Sky = new byte[count]
            };
            stream.ReadExactly(map.Vegetation);
            stream.ReadExactly(map.Rock);
            stream.ReadExactly(map.Sky);
            Span<byte> checksum = stackalloc byte[32];
            stream.ReadExactly(checksum);
            cancellation.ThrowIfCancellationRequested();
            return checksum.SequenceEqual(Checksum(key, header, map)) ? map : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Store(SemanticCacheKey key, SemanticMap map, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!Fits(map.Width, map.Height))
        {
            return;
        }

        var cells = map.Width * map.Height;
        var complete = map.Vegetation.Length == cells && map.Rock.Length == cells && map.Sky.Length == cells;
        if (!complete)
        {
            return;
        }

        var bucket = Path.Combine(directory, key.Digest[..2]);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(bucket);
            }
            else
            {
                Directory.CreateDirectory(bucket, PrivateDirectory);
            }

            // Contended or unavailable buckets can skip a write without delaying reconstruction.
            using var gate = new FileStream(Path.Combine(bucket, ".lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var destination = Path.Combine(bucket, key.Digest + ".map");
            var temporary = Path.Combine(bucket, ".pending");
            File.Delete(temporary);
            try
            {
                Write(temporary, key, map);
                cancellation.ThrowIfCancellationRequested();
                if (!File.Exists(destination))
                {
                    MakeRoom(bucket);
                }

                File.Move(temporary, destination, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The project checkpoint remains authoritative.
        }
    }

    private bool Fits(int width, int height)
    {
        return width > 0 && height > 0 && (long)width * height <= MaximumCells;
    }

    private void MakeRoom(string bucket)
    {
        var entries = new DirectoryInfo(bucket).GetFiles("*.map");
        if (entries.Length < 8)
        {
            return;
        }

        Array.Sort(entries, (left, right) => left.LastWriteTimeUtc.CompareTo(right.LastWriteTimeUtc));
        for (var index = 0; index <= entries.Length - 8; index++)
        {
            entries[index].Delete();
        }
    }

    private void Write(string path, SemanticCacheKey key, SemanticMap map)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header, map.Width);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], map.Height);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(header);
        stream.Write(map.Vegetation);
        stream.Write(map.Rock);
        stream.Write(map.Sky);
        stream.Write(Checksum(key, header, map));
    }

    private byte[] Checksum(SemanticCacheKey key, ReadOnlySpan<byte> header, SemanticMap map)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Convert.FromHexString(key.Digest));
        hash.AppendData(header);
        hash.AppendData(map.Vegetation);
        hash.AppendData(map.Rock);
        hash.AppendData(map.Sky);
        return hash.GetHashAndReset();
    }
}
