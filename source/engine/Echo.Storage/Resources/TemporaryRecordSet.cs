using Echo.Storage.Pages;
using Echo.Storage.Records;
namespace Echo.Storage.Resources;

public sealed class TemporaryRecordSet<T> : IDisposable
{
    private readonly string directory;
    private readonly RecordCodec<T> codec;
    private readonly PageCache cache;
    private readonly HashSet<TemporaryRecordFile<T>> files = [];
    private readonly object gate = new();
    private int sequence;
    private int deleting;
    private bool disposed;
    private bool disposing;
    private readonly bool preferResident;

    internal TemporaryRecordSet(string directory, RecordCodec<T> codec, PageCache cache, bool preferResident)
    {
        this.directory = Path.Combine(directory, "sort-" + Guid.NewGuid().ToString("N"));
        this.codec = codec;
        this.cache = cache;
        this.preferResident = preferResident;
        Directory.CreateDirectory(this.directory);
    }

    public TemporaryRecordFile<T> Write(IEnumerable<T> records)
    {
        TemporaryRecordFile<T> file;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed || disposing, this);
            file = new TemporaryRecordFile<T>(Path.Combine(directory, $"run-{sequence++}.bin"), codec, cache, preferResident);
            files.Add(file);
        }
        // Each worker owns its writer; the lock only protects file ownership.
        file.Write(records);
        return file;
    }

    public void Delete(TemporaryRecordFile<T> file)
    {
        lock (gate)
        {
            if (disposing || !files.Remove(file))
            {
                return;
            }

            deleting++;
        }

        try
        {
            file.Delete();
        }
        catch
        {
            lock (gate)
            {
                files.Add(file);
            }

            throw;
        }
        finally
        {
            lock (gate)
            {
                deleting--;
                Monitor.PulseAll(gate);
            }
        }
    }

    public void Dispose()
    {
        TemporaryRecordFile<T>[] remaining;
        lock (gate)
        {
            while (disposing)
            {
                Monitor.Wait(gate);
            }

            if (disposed)
            {
                return;
            }

            disposing = true;
            while (deleting > 0)
            {
                Monitor.Wait(gate);
            }

            remaining = files.ToArray();
        }

        var completed = false;
        try
        {
            foreach (var file in remaining)
            {
                file.Delete();
            }

            Directory.Delete(directory);
            completed = true;
        }
        finally
        {
            lock (gate)
            {
                if (completed)
                {
                    files.Clear();
                    disposed = true;
                }

                disposing = false;
                Monitor.PulseAll(gate);
            }
        }
    }
}
