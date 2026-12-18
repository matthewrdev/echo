using Echo.Meshing.Volumes;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

internal static class VolumeGapCandidates
{
    public static BinaryHashIndex<Grid, int>? Find(IReadOnlyDictionary<Grid, float> samples,
        CancellationToken cancellation, WorkBuffers? work, int maximumWorkers = 0)
    {
        cancellation.ThrowIfCancellationRequested();
        const int blockSize = 4096;
        const int gapsPerKey = 21;
        var workerLimit = Math.Min(8, maximumWorkers > 0 ? maximumWorkers : work?.Resources?.WorkerLimit ?? Echo.Resources.ResourceSizing.Processors());
        var workers = Math.Min(workerLimit, samples.Count / blockSize);
        if (workers < 2)
        {
            return FindSerial(samples, cancellation, work);
        }

        // Each key can emit seven missing positions on each of three axes.
        // Reserve the bounded input and output batches before starting workers.
        using var reservation = work?.TryReserveMemory(workers * (long)blockSize * (1 + gapsPerKey) * 12 + workers * 4L + 1024);
        if (work != null && reservation == null)
        {
            return FindSerial(samples, cancellation, work);
        }

        var keys = new Grid[workers * blockSize];
        var gaps = new Grid[keys.Length * gapsPerKey];
        var counts = new int[workers];
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
        BinaryHashIndex<Grid, int>? candidates = null;
        var sources = samples is VolumeRunIndex runs ? runs.GapSources(cancellation) : samples.Keys;
        using var source = sources.GetEnumerator();
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = 0;
            while (count < keys.Length && source.MoveNext())
            {
                keys[count++] = source.Current;
            }

            if (count == 0)
            {
                return candidates;
            }

            var blocks = (count + blockSize - 1) / blockSize;
            Parallel.For(0, blocks, options, block =>
            {
                var first = block * blockSize;
                var end = Math.Min(first + blockSize, count);
                var output = gaps.AsSpan(first * gapsPerKey, blockSize * gapsPerKey);
                var written = 0;
                for (var index = first; index < end; index++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    written += FindGaps(samples, keys[index], output[written..]);
                }

                counts[block] = written;
            });

            // Publish in input/axis order, retaining the serial algorithm's
            // candidate order and therefore its eventual vertex numbering.
            for (var block = 0; block < blocks; block++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (counts[block] == 0)
                {
                    continue;
                }

                candidates ??= CreateIndex(samples.Count, work, cancellation);
                var first = block * blockSize * gapsPerKey;
                for (var index = 0; index < counts[block]; index++)
                {
                    candidates.TryAdd(gaps[first + index], 0);
                }
            }
        }
    }

    private static BinaryHashIndex<Grid, int>? FindSerial(IReadOnlyDictionary<Grid, float> samples,
        CancellationToken cancellation, WorkBuffers? work)
    {
        BinaryHashIndex<Grid, int>? candidates = null;
        Span<Grid> gaps = stackalloc Grid[21];
        foreach (var key in samples.Keys)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = FindGaps(samples, key, gaps);
            if (count == 0)
            {
                continue;
            }

            candidates ??= CreateIndex(samples.Count, work, cancellation);
            for (var index = 0; index < count; index++)
            {
                candidates.TryAdd(gaps[index], 0);
            }
        }

        return candidates;
    }

    private static int FindGaps(IReadOnlyDictionary<Grid, float> samples, Grid key, Span<Grid> gaps)
    {
        var count = 0;
        for (var axis = 0; axis < 3; axis++)
        {
            var x = axis == 0 ? 1 : 0;
            var y = axis == 1 ? 1 : 0;
            var z = axis == 2 ? 1 : 0;
            if (samples.ContainsKey(key.Add(x, y, z)))
            {
                continue;
            }

            for (var span = 2; span <= 8; span++)
            {
                if (!samples.ContainsKey(key.Add(x * span, y * span, z * span)))
                {
                    continue;
                }

                for (var step = 1; step < span; step++)
                {
                    gaps[count++] = key.Add(x * step, y * step, z * step);
                }

                break;
            }
        }

        return count;
    }

    private static BinaryHashIndex<Grid, int> CreateIndex(int samples, WorkBuffers? work, CancellationToken cancellation)
        => new(Math.Min(samples, 4096), new GridRecordCodec(), new IntRecordCodec(), work, cancellation);
}
