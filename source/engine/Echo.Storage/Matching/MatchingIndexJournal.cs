using System.Diagnostics;
using Echo.Storage.Journals;
using Echo.Models;

namespace Echo.Storage.Matching;

public sealed class MatchingIndexJournal : IDisposable
{
    private BinaryJournal<MatchingIndexEntry>? journal;
    private readonly string path;
    private int written;
    private readonly List<MatchingIndexEntry> entries;
    private long lastFlush;

    internal MatchingIndexJournal(string path, List<MatchingIndexEntry> entries)
    {
        this.entries = entries;
        this.path = path;
        written = entries.Count;
    }

    public int Count => entries.Count;

    public void Append(MatchingIndexEntry entry, bool publish = true)
    {
        if (entry.Sequence < entries.Count)
        {
            if (entries[entry.Sequence] != entry)
            {
                throw new InvalidDataException("Matching journal does not belong to these run inputs.");
            }

            return;
        }

        if (entry.Sequence != entries.Count)
        {
            throw new InvalidDataException("Matching journal entries must be published in order.");
        }

        entries.Add(entry);
        if (!publish)
        {
            return;
        }

        WritePending();
        var now = Stopwatch.GetTimestamp();
        var durable = now - lastFlush >= Stopwatch.Frequency;
        journal!.Flush(durable);
        if (durable)
        {
            lastFlush = now;
        }
    }

    private void WritePending()
    {
        journal ??= new BinaryJournal<MatchingIndexEntry>(path, new MatchingIndexRecordCodec());
        while (written < entries.Count)
        {
            journal.Append(entries[written++], durable: false);
        }
    }

    public void CopyTo(string destination)
    {
        if (journal != null)
        {
            WritePending();
            journal.CopyTo(destination);
            return;
        }

        // A run with previews disabled needs only the completed-stage index.
        using var output = new BinaryJournal<MatchingIndexEntry>(destination, new MatchingIndexRecordCodec(), createNew: true);
        foreach (var entry in entries)
        {
            output.Append(entry, durable: false);
        }

        output.Flush();
    }

    public void Dispose()
    {
        if (journal == null)
        {
            return;
        }

        try
        {
            journal.Flush();
        }
        finally
        {
            journal.Dispose();
        }
    }
}
