using Echo.Storage.Resources;

namespace Echo.Fusion;

/// <summary>Merge disjoint X ranges without splitting a column between workers.</summary>
internal static class FusionRangeMerge
{
    public static IEnumerable<GridSpan> Merge(TemporaryRecordFile<GridSpan>[] inputs, FusionPhase phase,
        FusionGridPlanningOptions options, long limit, WorkBuffers? work, FusionPlanningProgress progress,
        CancellationToken cancellation, IEnumerable<GridSpan> fallback, bool countOnly = false)
    {
        var halo = phase is FusionPhase.HaloExpansion or FusionPhase.HaloCompletion;
        var count = inputs.Sum(input => input.Count);
        var capacity = count * (halo ? 4 : 1);
        var large = capacity >= 65536 && capacity <= Array.MaxLength;
        var bytes = (count + (countOnly ? 0 : capacity)) * 16 + 1048576;
        using var memory = large && options.Workers > 1 ? work?.TryReserveMemory(bytes) : null;
        if (memory == null)
        {
            foreach (var span in fallback)
            {
                yield return span;
            }

            yield break;
        }

        var parallel = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = options.Workers };
        var sources = new FusionRangeSource[halo ? 4 : inputs.Length];
        Parallel.For(0, inputs.Length, parallel, i =>
        {
            var values = GC.AllocateUninitializedArray<GridSpan>((int)inputs[i].Count);
            var cursor = 0;
            foreach (var item in inputs[i].Read())
            {
                if ((cursor & 4095) == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                values[cursor++] = item;
            }

            if (cursor != values.Length)
            {
                throw new InvalidDataException("Fusion range count changed during merge.");
            }

            sources[i] = new FusionRangeSource(values, 0, 0);
        });
        if (halo)
        {
            var values = sources[0].Spans;
            for (var i = 0; i < 4; i++)
            {
                var shift = i - 1;
                sources[i] = phase == FusionPhase.HaloExpansion
                    ? new FusionRangeSource(values, shift, 0) : new FusionRangeSource(values, 0, shift);
            }
        }

        var splits = Math.Min(256, options.Workers * 4);
        var largest = sources.MaxBy(source => source.Spans.Length);
        var bounds = new long[splits + 1];
        bounds[0] = long.MinValue + 2;
        bounds[splits] = long.MaxValue - 2;
        for (var i = 1; i < splits; i++)
        {
            bounds[i] = largest.At((int)((long)i * largest.Spans.Length / splits)).X;
        }

        var output = countOnly ? null : GC.AllocateUninitializedArray<GridSpan>((int)capacity);
        var starts = new int[splits];
        var lengths = new int[splits];
        var cells = new long[splits];
        Parallel.For(0, splits, parallel, split =>
        {
            // Sum of input offsets is a disjoint upper bound on output offsets.
            // Only the written prefixes are ever published, in increasing X order.
            var start = sources.Sum(source => source.LowerBound(bounds[split]));
            var end = sources.Sum(source => source.LowerBound(bounds[split + 1]));
            starts[split] = start;
            lengths[split] = MergeSlice(sources, bounds[split], bounds[split + 1], output, start,
                cancellation, out cells[split]);
            progress.AdvanceBy(end - start);
        });

        if (cells.Sum() > limit)
        {
            throw new FusionGridCapacityException();
        }

        if (output != null)
        {
            for (var split = 0; split < splits; split++)
            {
                for (var i = 0; i < lengths[split]; i++)
                {
                    if ((i & 4095) == 0)
                    {
                        cancellation.ThrowIfCancellationRequested();
                    }

                    yield return output[starts[split] + i];
                }
            }
        }
    }

    private static int MergeSlice(FusionRangeSource[] sources, long first, long end, GridSpan[]? output,
        int start, CancellationToken cancellation, out long cells)
    {
        var positions = new int[sources.Length];
        var ends = new int[sources.Length];
        var queue = new PriorityQueue<int, GridSpan>(sources.Length);
        for (var i = 0; i < sources.Length; i++)
        {
            positions[i] = sources[i].LowerBound(first);
            ends[i] = sources[i].LowerBound(end);
            if (positions[i] < ends[i])
            {
                queue.Enqueue(i, sources[i].At(positions[i]));
            }
        }

        var written = 0;
        var iterations = 0;
        cells = 0;
        GridSpan? pending = null;
        while (queue.TryPeek(out var source, out var span))
        {
            if ((iterations++ & 4095) == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            if (++positions[source] < ends[source])
            {
                queue.DequeueEnqueue(source, sources[source].At(positions[source]));
            }
            else
            {
                queue.Dequeue();
            }

            if (pending is { } current)
            {
                if (current.Joins(span))
                {
                    pending = current.Union(span);
                    continue;
                }

                cells = checked(cells + current.CellCount);
                if (output != null)
                {
                    output[start + written++] = current;
                }
            }

            pending = span;
        }

        if (pending is { } last)
        {
            cells = checked(cells + last.CellCount);
            if (output != null)
            {
                output[start + written++] = last;
            }
        }

        return written;
    }
}
