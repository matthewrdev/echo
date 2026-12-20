using System.Collections;
using Echo.Models;

namespace Echo.Geometry;

public sealed class ExcludedDepthSamples : IDepthSamples
{
    private readonly DepthView source;
    private readonly RegionCropFilter crop;
    private BitArray? excluded;

    public ExcludedDepthSamples(DepthView source, RegionCropFilter crop)
    {
        this.source = source;
        this.crop = crop;
    }

    public int Count => source.Map.SampleCount;

    public long MaskBytes => ((Count + 31L) / 32) * sizeof(int);

    public void PrepareMask(CancellationToken cancellation)
    {
        var mask = new BitArray(Count);
        Span<float> depths = stackalloc float[4096];
        for (var start = 0; start < Count;)
        {
            cancellation.ThrowIfCancellationRequested();
            var block = depths[..Math.Min(depths.Length, Count - start)];
            source.Map.ReadDepth(start, block);
            for (var offset = 0; offset < block.Length; offset++)
            {
                if (IsExcluded(start + offset, block[offset]))
                {
                    mask[start + offset] = true;
                }
            }

            start += block.Length;
        }

        excluded = mask;
    }

    public float DepthAt(int index)
    {
        var depth = source.Map.DepthAt(index);
        return (excluded?[index] ?? IsExcluded(index, depth)) ? 0 : depth;
    }

    public void ReadDepth(int start, Span<float> destination)
    {
        source.Map.ReadDepth(start, destination);
        if (excluded is { } mask)
        {
            for (var index = 0; index < destination.Length; index++)
            {
                if (mask[start + index])
                {
                    destination[index] = 0;
                }
            }

            return;
        }

        ApplyCrop(start, destination);
    }

    // A resident upload visits each sample once. Keep a single ordered read
    // and divide only the independent world projections between workers.
    public void ReadCroppedBlock(int start, Memory<float> destination, ParallelOptions options)
    {
        const int size = 16384;
        if (excluded != null || destination.Length <= size)
        {
            ReadDepth(start, destination.Span);
            return;
        }

        source.Map.ReadDepth(start, destination.Span);
        Parallel.For(0, 1 + (destination.Length - 1) / size, options, block =>
        {
            var offset = block * size;
            var count = Math.Min(size, destination.Length - offset);
            ApplyCrop(start + offset, destination.Span.Slice(offset, count));
        });
    }

    private void ApplyCrop(int start, Span<float> destination)
    {
        for (var index = 0; index < destination.Length; index++)
        {
            if (IsExcluded(start + index, destination[index]))
            {
                destination[index] = 0;
            }
        }
    }

    public float ConfidenceAt(int index) => DepthAt(index) > 0 ? source.Map.ConfidenceAt(index) : 0;

    private bool IsExcluded(int index, float depth)
    {
        if (!(depth > 0) || !float.IsFinite(depth))
        {
            return false;
        }

        var point = source.Point(index % source.Map.Width, index / source.Map.Width, depth);
        return crop.IsExcluded(point);
    }
}
