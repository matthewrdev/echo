using System.Collections;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Volumes;

// A column points to contiguous runs, each backed by the original ordered
// distances. Inferred samples are appended separately only after verification.
internal sealed class VolumeRunIndex : IReadOnlyDictionary<Grid, float>, IDisposable
{
    private readonly VolumeRunLayout layout;
    private readonly int[] columns;
    private readonly VolumeRun[] runs;
    private readonly float[] distances;
    private readonly PageMemoryReservation reservation;
    private BinaryHashIndex<Grid, float>? repairs;

    internal VolumeRunIndex(VolumeRunLayout layout, IList<VolumeSample> samples, PageMemoryReservation reservation,
        VolumeSample[] buffer, CancellationToken cancellation)
    {
        this.layout = layout;
        this.reservation = reservation;
        columns = GC.AllocateUninitializedArray<int>(layout.Columns + 1);
        runs = GC.AllocateUninitializedArray<VolumeRun>(layout.RunCount);
        distances = GC.AllocateUninitializedArray<float>(samples.Count);
        Load(samples, buffer, cancellation);
    }

    private void Load(IList<VolumeSample> samples, VolumeSample[] buffer, CancellationToken cancellation)
    {
        var nextColumn = 0;
        var run = 0;
        var offset = 0;
        for (var start = 0; start < distances.Length;)
        {
            cancellation.ThrowIfCancellationRequested();
            var block = buffer.AsSpan(0, Math.Min(buffer.Length, distances.Length - start));
            RecordListOperations.Read(samples, start, block);
            foreach (ref readonly var sample in block)
            {
                var key = layout.ToColumn(new Grid(sample.X, sample.Y, sample.Z));
                var column = (key.X - layout.MinX) * layout.Height + (key.Y - layout.MinY);
                if (column >= nextColumn)
                {
                    columns.AsSpan(nextColumn, column - nextColumn + 1).Fill(run);
                    nextColumn = column + 1;
                    runs[run++] = new VolumeRun(key.Z, key.Z, offset);
                }
                else if (key.Z != runs[run - 1].Last + 1)
                {
                    runs[run++] = new VolumeRun(key.Z, key.Z, offset);
                }
                else
                {
                    runs[run - 1] = runs[run - 1] with
                    {
                        Last = key.Z
                    };
                }

                distances[offset++] = sample.Distance;
            }

            start += block.Length;
        }

        columns.AsSpan(nextColumn).Fill(run);
    }

    public void AppendRepairs(BinaryHashIndex<Grid, float> additions) => repairs = additions;

    // Only a missing positive neighbour can start a gap. Walk the two
    // adjacent columns monotonically and skip the interval covered by all
    // three columns. The last point still needs checking along the run axis.
    internal IEnumerable<Grid> GapSources(CancellationToken cancellation)
    {
        if (repairs != null)
        {
            foreach (var key in Keys)
            {
                cancellation.ThrowIfCancellationRequested();
                yield return key;
            }

            yield break;
        }

        for (var column = 0; column < layout.Columns; column++)
        {
            cancellation.ThrowIfCancellationRequested();
            var x = column / layout.Height;
            var y = column % layout.Height;
            var right = x + 1 < layout.Width ? column + layout.Height : -1;
            var above = y + 1 < layout.Height ? column + 1 : -1;
            var first = right < 0 ? 0 : columns[right];
            var second = above < 0 ? 0 : columns[above];
            var firstEnd = right < 0 ? 0 : columns[right + 1];
            var secondEnd = above < 0 ? 0 : columns[above + 1];
            for (var index = columns[column]; index < columns[column + 1]; index++)
            {
                var run = runs[index];
                var z = run.First;
                while (z < run.Last)
                {
                    while (first < firstEnd && runs[first].Last < z)
                    {
                        first++;
                    }

                    while (second < secondEnd && runs[second].Last < z)
                    {
                        second++;
                    }

                    var covered = first < firstEnd && second < secondEnd
                        && runs[first].First <= z && runs[second].First <= z;
                    if (covered)
                    {
                        var last = Math.Min(runs[first].Last, runs[second].Last);
                        z = last >= run.Last ? run.Last : last + 1;
                        continue;
                    }

                    yield return layout.ToWorld(layout.MinX + x, layout.MinY + y, z++);
                }

                yield return layout.ToWorld(layout.MinX + x, layout.MinY + y, run.Last);
            }
        }
    }

    public int Count => checked(distances.Length + (repairs?.Count ?? 0));
    public IEnumerable<Grid> Keys => this.Select(entry => entry.Key);
    public IEnumerable<float> Values => this.Select(entry => entry.Value);
    public float this[Grid key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();

    public bool ContainsKey(Grid key) => Find(key) >= 0 || (repairs?.ContainsKey(key) ?? false);

    public bool TryGetValue(Grid key, out float value)
    {
        var index = Find(key);
        if (index >= 0)
        {
            value = distances[index];
            return true;
        }

        value = default;
        return repairs != null && repairs.TryGetValue(key, out value);
    }

    private int Find(Grid key)
    {
        var position = layout.ToColumn(key);
        var x = (uint)(position.X - layout.MinX);
        var y = (uint)(position.Y - layout.MinY);
        if (x >= layout.Width || y >= layout.Height)
        {
            return -1;
        }

        var column = (int)x * layout.Height + (int)y;
        var first = columns[column];
        var end = columns[column + 1];
        while (first < end)
        {
            var middle = first + ((end - first) >> 1);
            ref readonly var run = ref runs[middle];
            if (position.Z < run.First)
            {
                end = middle;
            }
            else if (position.Z > run.Last)
            {
                first = middle + 1;
            }
            else
            {
                return run.Offset + (position.Z - run.First);
            }
        }

        return -1;
    }

    public IEnumerator<KeyValuePair<Grid, float>> GetEnumerator()
    {
        for (var column = 0; column < layout.Columns; column++)
        {
            var x = column / layout.Height + layout.MinX;
            var y = column % layout.Height + layout.MinY;
            for (var index = columns[column]; index < columns[column + 1]; index++)
            {
                var run = runs[index];
                for (var step = 0; step <= run.Last - run.First; step++)
                {
                    yield return new KeyValuePair<Grid, float>(layout.ToWorld(x, y, run.First + step), distances[run.Offset + step]);
                }
            }
        }

        if (repairs != null)
        {
            foreach (var pair in repairs)
            {
                yield return pair;
            }
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void Dispose() => reservation.Dispose();
}
