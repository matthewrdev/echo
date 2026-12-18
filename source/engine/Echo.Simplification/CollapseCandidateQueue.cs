using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Simplification;

// One live candidate per undirected edge. Stable handles make heap movements
// update direct slots rather than hashing endpoints at every level. Removed
// links are recycled, so storage follows the peak live edge count.
internal sealed class CollapseCandidateQueue : IDisposable
{
    private readonly IList<int> buckets;
    private readonly PooledBuffer<int>? bucketBuffer;
    private readonly IList<CandidateQueueLink> links;
    private readonly IList<CandidatePayload> values;
    private readonly IList<CandidateHeapEntry> entries;
    private readonly IRecordList<CandidateHeapEntry>? pagedEntries;
    private int free = -1;

    public CollapseCandidateQueue(int expectedEdges, WorkBuffers? work, CancellationToken cancellation)
    {
        var capacity = 16;
        while (capacity < expectedEdges && capacity < 1 << 26)
        {
            capacity *= 2;
        }

        bucketBuffer = work == null ? new PooledBuffer<int>(capacity, -1) : null;
        buckets = work?.Filled(capacity, -1, new IntRecordCodec(), cancellation) ?? bucketBuffer!;
        links = work?.List(new CandidateQueueLinkCodec()) ?? new List<CandidateQueueLink>();
        values = work?.List(new CandidatePayloadCodec()) ?? new List<CandidatePayload>();
        entries = work?.List(new CandidateHeapEntryCodec()) ?? new List<CandidateHeapEntry>();
        pagedEntries = entries as IRecordList<CandidateHeapEntry>;
    }

    public void Dispose() => bucketBuffer?.Dispose();

    public int Count => entries.Count;
    internal int AllocatedHandles => links.Count;

    public bool Contains(int a, int b)
    {
        var first = Math.Min(a, b);
        var second = Math.Max(a, b);
        for (var handle = buckets[Bucket(first, second)]; handle >= 0;)
        {
            var link = links[handle];
            if (link.A == first && link.B == second)
            {
                return true;
            }

            handle = link.Next;
        }

        return false;
    }

    public void Retain(Func<Candidate, bool> predicate, CancellationToken cancellation)
    {
        var retained = 0;
        for (var index = 0; index < entries.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var item = entries[index];
            var candidate = ReadCandidate(item.Handle);
            if (predicate(candidate))
            {
                Write(retained++, item);
                continue;
            }

            var bucket = Bucket(candidate.A, candidate.B);
            var previous = -1;
            for (var handle = buckets[bucket]; handle >= 0;)
            {
                var link = links[handle];
                if (handle == item.Handle)
                {
                    if (previous < 0)
                    {
                        buckets[bucket] = link.Next;
                    }
                    else
                    {
                        links[previous] = links[previous] with
                        {
                            Next = link.Next
                        };
                    }

                    links[handle] = new CandidateQueueLink(-1, -1, free, -1);
                    free = handle;
                    break;
                }

                previous = handle;
                handle = link.Next;
            }
        }

        while (entries.Count > retained)
        {
            entries.RemoveAt(entries.Count - 1);
        }

        for (var index = (entries.Count - 2) / 4; index >= 0 && entries.Count > 1; index--)
        {
            cancellation.ThrowIfCancellationRequested();
            MoveDown(index, entries[index]);
        }
    }

    public void Offer(Candidate candidate, double priority, bool knownAbsent = false)
    {
        var bucket = Bucket(candidate.A, candidate.B);
        var head = buckets[bucket];
        for (var handle = knownAbsent ? -1 : head; handle >= 0;)
        {
            var link = links[handle];
            if (link.A == candidate.A && link.B == candidate.B)
            {
                values[handle] = new CandidatePayload(candidate);
                var updated = new CandidateHeapEntry(priority, handle);
                if (entries[link.Slot].Priority.CompareTo(priority) == 0)
                {
                    // Neighbour topology can change the revision stamps while
                    // leaving this edge's cost untouched. Its heap slot and
                    // handle remain valid, including equal-priority ordering.
                    return;
                }

                Replace(link.Slot, updated);
                return;
            }

            handle = link.Next;
        }

        var next = free;
        var added = new CandidateQueueLink(candidate.A, candidate.B, head, entries.Count);
        if (next < 0)
        {
            next = links.Count;
            links.Add(added);
            values.Add(new CandidatePayload(candidate));
        }
        else
        {
            free = links[next].Next;
            links[next] = added;
            values[next] = new CandidatePayload(candidate);
        }

        buckets[bucket] = next;
        var item = new CandidateHeapEntry(priority, next);
        entries.Add(item);
        // The handle and heap entry already agree on the appended slot.
        // Only rewrite them if the new item actually rises.
        TryMoveUp(entries.Count - 1, item);
    }

    public bool Remove(int a, int b)
    {
        var first = Math.Min(a, b);
        var second = Math.Max(a, b);
        var bucket = Bucket(first, second);
        var previous = -1;
        for (var handle = buckets[bucket]; handle >= 0;)
        {
            var link = links[handle];
            if (link.A == first && link.B == second)
            {
                if (previous < 0)
                {
                    buckets[bucket] = link.Next;
                }
                else
                {
                    links[previous] = links[previous] with
                    {
                        Next = link.Next
                    };
                }

                links[handle] = new CandidateQueueLink(-1, -1, free, -1);
                free = handle;
                var last = entries[^1];
                entries.RemoveAt(entries.Count - 1);
                if (link.Slot < entries.Count)
                {
                    Replace(link.Slot, last);
                }

                return true;
            }

            previous = handle;
            handle = link.Next;
        }

        return false;
    }

    public bool TryDequeue(out Candidate candidate)
    {
        if (entries.Count == 0)
        {
            candidate = default;
            return false;
        }

        candidate = ReadCandidate(entries[0].Handle);
        Remove(candidate.A, candidate.B);
        return true;
    }

    private Candidate ReadCandidate(int handle)
    {
        var link = links[handle];
        var payload = values[handle];
        return new Candidate(link.A, link.B, payload.RevisionA, payload.RevisionB, payload.Position, payload.Error);
    }

    private void Replace(int slot, CandidateHeapEntry item)
    {
        if (!TryMoveUp(slot, item))
        {
            MoveDown(slot, item);
        }
    }

    private bool TryMoveUp(int slot, CandidateHeapEntry item)
    {
        var initial = slot;
        while (slot > 0)
        {
            var parent = (slot - 1) / 4;
            var previous = entries[parent];
            if (item.Priority.CompareTo(previous.Priority) >= 0)
            {
                break;
            }

            Write(slot, previous);
            slot = parent;
        }

        if (slot == initial)
        {
            return false;
        }

        Write(slot, item);
        return true;
    }

    private void MoveDown(int slot, CandidateHeapEntry item)
    {
        // Heap movement needs only a priority and stable handle. Keep the
        // 40-byte candidate payload in its handle slot instead of copying it
        // through every heap level and fetching it for all four children.
        Span<CandidateHeapEntry> children = stackalloc CandidateHeapEntry[4];
        while ((long)slot * 4 + 1 < entries.Count)
        {
            var first = slot * 4 + 1;
            var count = (int)Math.Min(4L, entries.Count - (long)first);
            if (pagedEntries != null)
            {
                pagedEntries.ReadRange(first, children[..count]);
            }
            else
            {
                for (var index = 0; index < count; index++)
                {
                    children[index] = entries[first + index];
                }
            }

            var child = first;
            var best = children[0];
            for (var index = 1; index < count; index++)
            {
                if (children[index].Priority.CompareTo(best.Priority) < 0)
                {
                    child = first + index;
                    best = children[index];
                }
            }

            if (item.Priority.CompareTo(best.Priority) <= 0)
            {
                break;
            }

            Write(slot, best);
            slot = child;
        }

        Write(slot, item);
    }

    private void Write(int slot, CandidateHeapEntry item)
    {
        entries[slot] = item;
        links[item.Handle] = links[item.Handle] with
        {
            Slot = slot
        };
    }

    private int Bucket(int a, int b)
    {
        var hash = unchecked((uint)a * 0x9e3779b9u + (uint)b);
        hash ^= hash >> 16;
        hash *= 0x85ebca6bu;
        hash ^= hash >> 13;
        return (int)(hash & (uint)(buckets.Count - 1));
    }
}
