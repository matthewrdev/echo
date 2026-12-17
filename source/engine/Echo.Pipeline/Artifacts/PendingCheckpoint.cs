using Echo.Storage.Artifacts;

namespace Echo.Pipeline.Artifacts;

/// <summary>A guided pair waiting for durable publication. A reused checkpoint has no staged files.</summary>
public sealed class PendingCheckpoint : IDisposable
{
    private string? temporary;
    private Action? publish;
    private Action? report;
    private int flushed;

    internal PendingCheckpoint()
    {
    }

    internal StagedArtifactFiles? Files
    {
        get; private set;
    }

    internal void Begin(string directory)
    {
        temporary = directory;
        Files = new StagedArtifactFiles(directory);
    }

    internal void OnPublish(Action action) => publish = action;
    internal void OnReport(Action action) => report = action;

    internal void Flush(int index)
    {
        Files!.Flush(index);
        Interlocked.Increment(ref flushed);
    }

    internal void Commit()
    {
        if (Files != null)
        {
            if (publish == null || flushed != Files.Count)
            {
                throw new InvalidOperationException("The checkpoint is not durable.");
            }

            publish();
            temporary = null;
        }

        report?.Invoke();
    }

    public void Dispose()
    {
        Files?.Dispose();
        if (temporary != null && Directory.Exists(temporary))
        {
            Directory.Delete(temporary, true);
        }
    }
}
