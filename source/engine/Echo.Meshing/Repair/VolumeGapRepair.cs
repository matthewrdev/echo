using System.Buffers;
using Echo.Meshing.Volumes;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Repair;

internal static class VolumeGapRepair
{
    public static IReadOnlyDictionary<Grid, float> Complete(FusedVolume volume, CancellationToken cancellation, WorkBuffers? work = null, Action<string>? progress = null, VolumeRunIndex? runs = null)
    {
        IReadOnlyDictionary<Grid, float> samples = runs == null ? IndexSamples(volume, cancellation, work) : runs;
        progress?.Invoke($"Indexed {samples.Count:N0} volume samples; finding bounded gaps…");
        using var scratch = work?.CreateScope();
        var candidates = VolumeGapCandidates.Find(samples, cancellation, scratch);

        if (candidates == null)
        {
            return samples;
        }
        // Interpolate bounded gaps bracketed on two independent axes. Read only
        // the original field, so completion cannot recursively expand a scan.
        // Agreement between the two interpolants rejects discontinuities while
        // allowing a locally planar ground surface to span sparse observations.
        IList<VolumeGapSample> repaired = scratch?.List(new VolumeGapSampleCodec()) ?? new List<VolumeGapSample>();
        VerifyGaps(samples, candidates, volume.VoxelSize, repaired, scratch, cancellation);
        var destination = samples as BinaryHashIndex<Grid, float>
            ?? new BinaryHashIndex<Grid, float>(repaired.Count, new GridRecordCodec(), new FloatRecordCodec(), work, cancellation);
        foreach (var entry in repaired)
        {
            cancellation.ThrowIfCancellationRequested();
            destination.Add(entry.Key, entry.Value);
        }

        runs?.AppendRepairs(destination);
        return samples;
    }

    private static BinaryHashIndex<Grid, float> IndexSamples(FusedVolume volume, CancellationToken cancellation, WorkBuffers? work)
    {
        var samples = new BinaryHashIndex<Grid, float>(volume.Samples.Count, new GridRecordCodec(), new FloatRecordCodec(), work, cancellation);
        var buffer = ArrayPool<VolumeSample>.Shared.Rent(4096);
        try
        {
            for (var start = 0; start < volume.Samples.Count;)
            {
                cancellation.ThrowIfCancellationRequested();
                var block = buffer.AsSpan(0, Math.Min(buffer.Length, volume.Samples.Count - start));
                RecordListOperations.Read(volume.Samples, start, block);
                foreach (ref readonly var sample in block)
                {
                    samples.Add(new Grid(sample.X, sample.Y, sample.Z), sample.Distance);
                }

                start += block.Length;
            }
        }
        finally
        {
            ArrayPool<VolumeSample>.Shared.Return(buffer);
        }

        return samples;
    }

    private static void VerifyGaps(IReadOnlyDictionary<Grid, float> samples, BinaryHashIndex<Grid, int> candidates,
        double voxelSize, IList<VolumeGapSample> repaired, WorkBuffers? work, CancellationToken cancellation)
    {
        const int batchSize = 16384;
        var resources = work?.Resources;
        var large = candidates.Count >= batchSize;
        using var reservation = large ? work?.TryReserveMemory(batchSize * 16L + 256) : null;
        var canBatch = large && (work == null || reservation != null);
        using var lease = canBatch ? resources?.TryAcquire(new Echo.Resources.ResourceRequest(
            "Verify volume gaps", batchSize, 0, MinimumItemsPerWorker: 512), cancellation) : null;
        var workers = lease?.Allocation.Workers ?? (resources == null ? Echo.Resources.ResourceSizing.Processors() : 1);
        if (!canBatch || workers < 2)
        {
            foreach (var key in candidates.Keys)
            {
                cancellation.ThrowIfCancellationRequested();
                var value = Interpolate(samples, key, voxelSize);
                if (float.IsFinite(value))
                {
                    repaired.Add(new VolumeGapSample(key, value));
                }
            }

            return;
        }

        // Read the frozen lattice concurrently, publish in original key order.
        var batch = new VolumeGapSample[batchSize];
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
        using var keys = candidates.Keys.GetEnumerator();
        while (true)
        {
            var count = 0;
            while (count < batchSize && keys.MoveNext())
            {
                batch[count++] = new VolumeGapSample(keys.Current, 0);
            }

            if (count == 0)
            {
                return;
            }

            Parallel.For(0, count, options, index =>
            {
                var key = batch[index].Key;
                batch[index] = new VolumeGapSample(key, Interpolate(samples, key, voxelSize));
            });

            foreach (ref readonly var entry in batch.AsSpan(0, count))
            {
                if (float.IsFinite(entry.Value))
                {
                    repaired.Add(entry);
                }
            }
        }
    }

    private static float Interpolate(IReadOnlyDictionary<Grid, float> samples, Grid key, double voxelSize)
    {
        var count = 0;
        double sum = 0;
        double weight = 0;
        var minimum = double.PositiveInfinity;
        var maximum = double.NegativeInfinity;
        for (var axis = 0; axis < 3; axis++)
        {
            var x = axis == 0 ? 1 : 0;
            var y = axis == 1 ? 1 : 0;
            var z = axis == 2 ? 1 : 0;
            var beforeStep = Bracket(samples, key, -x, -y, -z, out var before);
            var afterStep = Bracket(samples, key, x, y, z, out var after);
            var span = beforeStep + afterStep;
            var bracketed = beforeStep > 0 && afterStep > 0 && span <= 8;
            if (!bracketed)
            {
                continue;
            }

            var value = ((double)before * afterStep + (double)after * beforeStep) / span;
            if (!double.IsFinite(value) || Math.Abs(before - after) > voxelSize * span * 2)
            {
                count = 0;
                break;
            }

            minimum = Math.Min(minimum, value);
            maximum = Math.Max(maximum, value);
            var confidence = 1.0 / (span * span);
            sum += value * confidence;
            weight += confidence;
            count++;
        }

        return count >= 2 && maximum - minimum <= voxelSize * .5 ? (float)(sum / weight) : float.NaN;
    }

    private static int Bracket(IReadOnlyDictionary<Grid, float> samples, Grid key, int x, int y, int z, out float value)
    {
        for (var step = 1; step < 8; step++)
        {
            if (samples.TryGetValue(key.Add(x * step, y * step, z * step), out value))
            {
                return step;
            }
        }

        value = 0;
        return 0;
    }
}
