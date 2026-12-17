namespace Echo.Storage.Artifacts;

/// <summary>Files in one private checkpoint directory. Keep the original handles until the batch is durable.</summary>
public sealed class StagedArtifactFiles : IDisposable
{
    private readonly List<FileStream> streams = [];
    private readonly Dictionary<string, string> checksums = [];
    private readonly string directory;

    public StagedArtifactFiles(string directory)
    {
        this.directory = directory;
    }

    public int Count => streams.Count;

    public Dictionary<string, string> Snapshot() => new(checksums, StringComparer.Ordinal);

    public string Write(string name, Action<Stream> write, bool contentAddressed = false)
    {
        if (name != Path.GetFileName(name) || name is "." or "..")
        {
            throw new ArgumentException("Expected a checkpoint filename.", nameof(name));
        }

        var path = Path.Combine(directory, name);
        var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Delete, 65536, FileOptions.SequentialScan);
        streams.Add(output);
        using var hashing = new ChecksummedWriteStream(output);
        write(hashing);
        output.Flush(false);
        var checksum = hashing.CompleteChecksum() ?? throw new InvalidDataException("Staged files require sequential writes.");
        if (contentAddressed)
        {
            name = Path.GetFileNameWithoutExtension(name) + "-" + checksum + Path.GetExtension(name);
            File.Move(path, Path.Combine(directory, name));
        }

        checksums.Add(name, checksum);
        return name;
    }

    public void Flush(int index)
    {
        using var stream = streams[index];
        stream.Flush(true);
    }

    public void Dispose()
    {
        foreach (var stream in streams)
        {
            stream.Dispose();
        }
    }
}
