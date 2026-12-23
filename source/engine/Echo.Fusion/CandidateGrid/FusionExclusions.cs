using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Fusion;

internal static class FusionExclusions
{
    internal static bool PreserveGrid(Settings settings, int original, int retained)
    {
        var automaticPolygon = settings.FusionVoxelSize == 0 && settings.GpsPolygons is { Count: > 0 };
        var boundaryTrim = retained < original && retained * 10L >= original * 9L;
        return automaticPolygon && boundaryTrim && !settings.ExclusionRegions.Any(region => region.Enabled);
    }

    public static DenseCloudData Filter(DenseCloudData cloud, RegionCropFilter crop,
        CancellationToken cancellation, WorkBuffers? work)
    {
        if (!crop.HasRegions)
        {
            return cloud;
        }

        var samples = cloud.Samples;
        using var buffer = new PooledBuffer<DenseSample>(Math.Min(4096, samples.Count));
        DenseCloudData? result = null;
        for (var start = 0; start < samples.Count;)
        {
            cancellation.ThrowIfCancellationRequested();
            var block = buffer.Span[..Math.Min(buffer.Count, samples.Count - start)];
            RecordListOperations.Read(samples, start, block);
            var retained = 0;
            foreach (var sample in block)
            {
                if (!crop.IsExcluded(new V3(sample.X, sample.Y, sample.Z)))
                {
                    block[retained++] = sample;
                }
            }

            if (retained != block.Length && result == null)
            {
                result = new DenseCloudData
                {
                    ImageIds = cloud.ImageIds,
                    InputSamples = cloud.InputSamples,
                    Samples = work?.List(new DenseRecordCodec()) ?? []
                };
                CopyPrefix(samples, start, result.Samples, cancellation);
            }

            if (result != null)
            {
                Append(result.Samples, block[..retained]);
            }

            start += block.Length;
        }

        // A fully retained cloud needs no second set of paged records.
        if (result == null)
        {
            return cloud;
        }

        if (result.Samples.Count < 30)
        {
            throw new EchoException("Fewer than 30 dense points remain after cropping. Adjust or disable a crop region before fusion.", 5);
        }

        return result;
    }

    private static void CopyPrefix(IList<DenseSample> source, int count, IList<DenseSample> destination, CancellationToken cancellation)
    {
        using var buffer = new PooledBuffer<DenseSample>(Math.Min(4096, count));
        for (var start = 0; start < count;)
        {
            cancellation.ThrowIfCancellationRequested();
            var block = buffer.Span[..Math.Min(buffer.Count, count - start)];
            RecordListOperations.Read(source, start, block);
            Append(destination, block);
            start += block.Length;
        }
    }

    private static void Append(IList<DenseSample> destination, ReadOnlySpan<DenseSample> samples)
    {
        if (destination is PagedList<DenseSample> paged)
        {
            paged.AddRange(samples);
            return;
        }

        foreach (var sample in samples)
        {
            destination.Add(sample);
        }
    }
}
