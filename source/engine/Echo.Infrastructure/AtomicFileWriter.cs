using Echo.Storage.Artifacts;
using Echo.Storage;

namespace Echo.Infrastructure;

public sealed class AtomicFileWriter : IAtomicFileWriter
{
    private readonly IArtifactWriteObserver writes;

    public AtomicFileWriter(IArtifactWriteObserver writes)
    {
        this.writes = writes;
    }

    public string? AtomicWrite(string path, Action<Stream> write, bool durable = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            string? checksum;
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var hashing = new ChecksummedWriteStream(stream))
            {
                write(hashing);
                stream.Flush(durable);
                checksum = hashing.CompleteChecksum();
            }

            File.Move(temporary, path, true);
            if (checksum != null)
            {
                writes.Record(path, checksum);
            }

            return checksum;
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
