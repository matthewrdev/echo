using System.Runtime.ExceptionServices;
using Echo.Models;
using Echo.Resources;
using Echo.Storage.Pages;

namespace Echo.Fusion;

// A large cloud can exceed the page cache. Gather the three deterministic
// sample sequences during one forward scan per worker, before planning any
// spacing. Index arithmetic matches each original sampler, including tails.
internal sealed class FusionGridSurvey
{
    internal const int BlockSize = 4096;

    public FusionGridSurvey(PagedList<DenseSample> points, List<string> imageIds, int rayCount, int workers,
        CancellationToken cancellation, ResourceSession? stage = null)
    {
        using var lease = stage?.Acquire(new ResourceRequest("Fusion survey", points.Count, 0,
            workers, MinimumItemsPerWorker: 32768), cancellation);
        workers = lease?.Allocation.Workers ?? workers;
        var count = points.Count;
        var footprintStride = FusionFootprint.Stride(count);
        var axisStride = FusionGridAxes.Stride(count);
        var footprints = new DenseSample[1 + (count - 1) / footprintStride];
        var axes = new DenseSample[1 + (count - 1) / axisStride];
        var rays = new DenseSample[rayCount];
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
        try
        {
            Parallel.For(0, workers, options, Read);
        }
        catch (AggregateException error)
        {
            ExceptionDispatchInfo.Throw(error.Flatten().InnerExceptions[0]);
        }

        Footprints = new DenseCloudData { ImageIds = imageIds, Samples = footprints };
        Axes = new DenseCloudData { ImageIds = imageIds, Samples = axes };
        Rays = new DenseCloudData { ImageIds = imageIds, Samples = rays };

        void Read(int worker)
        {
            var block = new DenseSample[BlockSize];
            var start = (int)(worker * (long)count / workers);
            var end = (int)((worker + 1L) * count / workers);
            while (start < end)
            {
                cancellation.ThrowIfCancellationRequested();
                var length = Math.Min(block.Length, end - start);
                points.ReadSequential(start, block.AsSpan(0, length));
                CopyStride(block, start, length, footprintStride, footprints);
                CopyStride(block, start, length, axisStride, axes);
                // Invert floor(index * count / rayCount) to find the first
                // and one-past-last probe indices owned by this block.
                var first = (int)((start * (long)rayCount + count - 1) / count);
                var stop = (int)(((start + length) * (long)rayCount + count - 1) / count);
                for (var index = first; index < stop; index++)
                {
                    rays[index] = block[(int)(index * (long)count / rayCount) - start];
                }

                start += length;
            }
        }
    }

    public DenseCloudData Footprints
    {
        get;
    }

    public DenseCloudData Axes
    {
        get;
    }

    public DenseCloudData Rays
    {
        get;
    }

    private void CopyStride(DenseSample[] block, int start, int length, int stride, DenseSample[] output)
    {
        var first = (start + (long)stride - 1) / stride;
        for (var position = first * stride; position < start + length; position += stride)
        {
            output[position / stride] = block[position - start];
        }
    }
}
