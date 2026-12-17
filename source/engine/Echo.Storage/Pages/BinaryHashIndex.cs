using System.Collections;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Storage.Pages;

// Scratch lookup with stable insertion order. Buckets and collision chains use
// the same bounded page cache as geometry; no database or per-lookup allocation.
// A caller supplies the expected size to avoid rebuilding large indexes.
public sealed class BinaryHashIndex<TKey, TValue> : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private IList<int> buckets;
    private readonly IList<HashIndexEntry<TKey, TValue>> entries;
    private readonly EqualityComparer<TKey> comparer = EqualityComparer<TKey>.Default;
    private readonly WorkBuffers? work;
    private readonly Func<TKey, uint>? bucketHash;
    private readonly CancellationToken cancellation;

    public BinaryHashIndex(int expectedCount, RecordCodec<TKey> keys, RecordCodec<TValue> values,
        WorkBuffers? work = null, CancellationToken cancellation = default, Func<TKey, uint>? bucketHash = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        cancellation.ThrowIfCancellationRequested();
        this.work = work;
        this.bucketHash = bucketHash;
        this.cancellation = cancellation;
        var count = 16;
        while (count < expectedCount && count < 1 << 26)
        {
            count *= 2;
        }

        if (work != null)
        {
            buckets = work.Filled(count, -1, new IntRecordCodec(), cancellation);
        }
        else
        {
            var initialBuckets = new int[count];
            initialBuckets.AsSpan().Fill(-1);
            buckets = initialBuckets;
        }
        entries = work?.List(new HashIndexEntryCodec<TKey, TValue>(keys, values)) ?? new List<HashIndexEntry<TKey, TValue>>();
    }

    public int Count => entries.Count;

    public IEnumerable<TKey> Keys
    {
        get
        {
            for (var index = 0; index < entries.Count; index++)
            {
                yield return entries[index].Key;
            }
        }
    }

    public IEnumerable<TValue> Values
    {
        get
        {
            for (var index = 0; index < entries.Count; index++)
            {
                yield return entries[index].Value;
            }
        }
    }

    public TValue this[TKey key]
    {
        get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
        set
        {
            var bucket = Bucket(key);
            var head = buckets[bucket];
            var index = Find(key, head, out var entry);
            if (index >= 0)
            {
                entries[index] = entry with
                {
                    Value = value
                };
            }
            else
            {
                Append(key, value, bucket, head);
            }
        }
    }

    public bool AddOrUpdate(TKey key, TValue initial, Func<TValue, TValue> update, out TValue previous)
        => AddOrUpdate(key, initial, update, (value, apply) => apply(value), out previous);

    public bool AddOrUpdate<TState>(TKey key, TValue initial, TState state, Func<TValue, TState, TValue> update, out TValue previous)
    {
        var bucket = Bucket(key);
        var head = buckets[bucket];
        var index = Find(key, head, out var entry);
        if (index >= 0)
        {
            previous = entry.Value;
            entries[index] = entry with
            {
                Value = update(previous, state)
            };
            return true;
        }

        previous = default!;
        Append(key, initial, bucket, head);
        return false;
    }

    public bool TryAdd(TKey key, TValue value) => TryAdd(key, value, out _);

    public bool TryAdd(TKey key, TValue value, out TValue existing)
    {
        var bucket = Bucket(key);
        var head = buckets[bucket];
        if (Find(key, head, out var entry) >= 0)
        {
            existing = entry.Value;
            return false;
        }

        existing = default!;
        Append(key, value, bucket, head);
        return true;
    }

    public void Add(TKey key, TValue value)
    {
        if (!TryAdd(key, value))
        {
            throw new ArgumentException("Duplicate key.", nameof(key));
        }
    }

    public bool ContainsKey(TKey key) => Find(key, buckets[Bucket(key)], out _) >= 0;

    public bool TryGetValue(TKey key, out TValue value)
    {
        var found = Find(key, buckets[Bucket(key)], out var entry) >= 0;
        value = found ? entry.Value : default!;
        return found;
    }

    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
    {
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            yield return new KeyValuePair<TKey, TValue>(entry.Key, entry.Value);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private void Append(TKey key, TValue value, int bucket, int head)
    {
        if (entries.Count >= buckets.Count * 2L && buckets.Count < 1 << 26)
        {
            Grow();
            bucket = Bucket(key);
            head = buckets[bucket];
        }

        var index = entries.Count;
        entries.Add(new HashIndexEntry<TKey, TValue>(key, value, head));
        buckets[bucket] = index;
    }

    private void Grow()
    {
        var previous = buckets;
        var count = checked(previous.Count * 2);
        if (work != null)
        {
            buckets = work.Filled(count, -1, new IntRecordCodec(), cancellation);
        }
        else
        {
            var initialBuckets = new int[count];
            initialBuckets.AsSpan().Fill(-1);
            buckets = initialBuckets;
        }
        for (var index = 0; index < entries.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var entry = entries[index];
            var bucket = Bucket(entry.Key);
            entries[index] = entry with
            {
                Next = buckets[bucket]
            };
            buckets[bucket] = index;
        }

        (previous as IDisposable)?.Dispose();
    }

    private int Find(TKey key, int index, out HashIndexEntry<TKey, TValue> entry)
    {
        while (index >= 0)
        {
            entry = entries[index];
            if (comparer.Equals(entry.Key, key))
            {
                return index;
            }

            index = entry.Next;
        }

        entry = default;
        return -1;
    }

    private int Bucket(TKey key)
    {
        if (bucketHash != null)
        {
            return (int)(bucketHash(key) & (uint)(buckets.Count - 1));
        }

        var hash = unchecked((uint)comparer.GetHashCode(key));
        hash ^= hash >> 16;
        hash *= 0x85ebca6bu;
        hash ^= hash >> 13;
        return (int)(hash & (uint)(buckets.Count - 1));
    }
}
