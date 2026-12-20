using System.Numerics;

namespace Echo.Fusion;

internal sealed class FusionGridBatch
{
    private readonly int[] columns;
    private int count;
    private readonly GridSpan[] spans;
    private GridSpan[]? scratch;
    private readonly FusionGridRuns runs;
    private readonly GridAxis axis;
    private GridSpan? pending;

    public FusionGridBatch(int capacity, FusionGridRuns runs, GridAxis axis)
    {
        columns = new int[BitOperations.RoundUpToPowerOf2((uint)capacity)];
        spans = new GridSpan[capacity];
        this.runs = runs;
        this.axis = axis;
    }

    public void Add(Grid world)
    {
        var cell = FusionGridAxes.ToStorage(world, axis);
        if (pending is { } previous)
        {
            var sameColumn = cell.X == previous.X && cell.Y == previous.Y;
            // Each cell covers [Z - 1, Z + 2]. Gaps up to four cells
            // produce touching or overlapping intervals after expansion.
            var adjacent = cell.Z >= (long)previous.FirstZ - 4 && cell.Z <= (long)previous.LastZ + 4;
            if (sameColumn && adjacent)
            {
                pending = new GridSpan(cell.X, cell.Y, Math.Min(previous.FirstZ, cell.Z), Math.Max(previous.LastZ, cell.Z));
                return;
            }
        }

        CommitPending();
        pending = new GridSpan(cell.X, cell.Y, cell.Z, cell.Z);
    }

    public void Flush()
    {
        CommitPending();
        FlushRanges();
    }

    private void CommitPending()
    {
        if (pending is { } span)
        {
            // Expand exactly once before sorting. Each worker can now
            // coalesce the halo before writing any temporary runs.
            pending = null;
            var expanded = new GridSpan(span.X, span.Y, span.FirstZ - 1, span.LastZ + 2);
            // Neighbouring rays often revisit a column in the previous image row.
            // Only join touching intervals. A hash collision or gap leaves the old
            // interval intact for the exact sorted merge at the end of the batch.
            var hash = unchecked((uint)span.X * 0x9e3779b1u ^ (uint)span.Y * 0x85ebca6bu);
            var bucket = (int)((hash ^ (hash >> 16)) & (uint)(columns.Length - 1));
            var previous = columns[bucket] - 1;
            if (previous >= 0)
            {
                ref var existing = ref spans[previous];
                var sameColumn = existing.X == span.X && existing.Y == span.Y;
                var touches = expanded.FirstZ <= (long)existing.LastZ + 1 && existing.FirstZ <= (long)expanded.LastZ + 1;
                if (sameColumn && touches)
                {
                    existing = new GridSpan(span.X, span.Y, Math.Min(existing.FirstZ, expanded.FirstZ), Math.Max(existing.LastZ, expanded.LastZ));
                    return;
                }
            }

            spans[count++] = expanded;
            columns[bucket] = count;
            if (count == spans.Length)
            {
                FlushRanges();
            }
        }
    }

    private void FlushRanges()
    {
        if (count == 0)
        {
            return;
        }

        var sorted = spans;
        if (count >= 16384)
        {
            scratch ??= GC.AllocateUninitializedArray<GridSpan>(spans.Length);
        }

        if (scratch != null && FusionSpanSort.TrySort(spans.AsSpan(0, count), scratch, columns))
        {
            sorted = scratch;
        }
        else
        {
            Array.Sort(spans, 0, count);
        }

        runs.Add(sorted.Take(count));
        count = 0;
        Array.Clear(columns);
    }
}
