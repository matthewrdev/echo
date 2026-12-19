using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using SkiaSharp;

namespace Echo.DenseCloud;

internal static class CloudRowProcessor
{
    public static void ProcessImage(DepthView view, DepthView[] neighbours, int imageIndex, SKColor[] colours,
        Settings settings, CloudExecutionPlan plan, CloudRowBatch[] batches, DenseCloudData cloud,
        CloudBuildProgress status, ParallelOptions options, CloudPreviewSampler? previewSamples, int[]? support, IWorkPacing? pacing)
    {
        var rows = plan.RowsPerBatch;
        var count = (view.Map.Height + rows - 1) / rows;
        var cancellation = options.CancellationToken;
        void Process(int index)
        {
            var start = index * rows;
            var end = Math.Min(view.Map.Height, start + rows);
            ProcessRows(view, neighbours, imageIndex, colours, settings, start, end, batches[index % batches.Length], cancellation, support);
        }

        // Keep the paced mobile path at explicit checkpoints. Desktop jobs refill
        // each rented slot as soon as its previous samples have been published.
        if (pacing != null || batches.Length == 1 || count <= batches.Length)
        {
            for (var start = 0; start < count; start += batches.Length)
            {
                pacing?.Checkpoint(cancellation);
                options.MaxDegreeOfParallelism = pacing?.LimitWorkers(plan.Workers) ?? plan.Workers;
                var end = Math.Min(count, start + batches.Length);
                Parallel.For(start, end, options, Process);
                cancellation.ThrowIfCancellationRequested();
                var completed = 0;
                for (var slot = 0; slot < end - start; slot++)
                {
                    Publish(batches[slot], cloud, previewSamples);
                    completed += batches[slot].Rows;
                }

                status.Advance(view.Map.ImageId, imageIndex, completed, end == count, cloud);
            }

            return;
        }

        var pending = new Task[batches.Length];
        Task Start(int index) => Task.Run(() => Process(index), cancellation);
        try
        {
            for (var slot = 0; slot < pending.Length; slot++)
            {
                pending[slot] = Start(slot);
            }

            var completed = 0;
            for (var index = 0; index < count; index++)
            {
                var slot = index % batches.Length;
                pending[slot].GetAwaiter().GetResult();
                cancellation.ThrowIfCancellationRequested();
                Publish(batches[slot], cloud, previewSamples);
                completed += batches[slot].Rows;
                if (index + pending.Length < count)
                {
                    pending[slot] = Start(index + pending.Length);
                }

                if (slot == pending.Length - 1 || index + 1 == count)
                {
                    status.Advance(view.Map.ImageId, imageIndex, completed, index + 1 == count, cloud);
                    completed = 0;
                }
            }
        }
        finally
        {
            // No worker can outlive its borrowed depth, support or sample buffer.
            foreach (var job in pending)
            {
                job?.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            }
        }
    }

    private static void Publish(CloudRowBatch batch, DenseCloudData cloud, CloudPreviewSampler? previewSamples)
    {
        var accepted = batch.Samples.AsSpan(0, batch.Count);
        if (cloud.Samples is PagedList<DenseSample> paged)
        {
            paged.AddRange(accepted);
        }
        else if (cloud.Samples is List<DenseSample> resident)
        {
            resident.AddRange(accepted);
        }
        else
        {
            foreach (var sample in accepted)
            {
                cloud.Samples.Add(sample);
            }
        }

        if (previewSamples != null)
        {
            foreach (var sample in accepted)
            {
                previewSamples.Add(sample);
            }
        }

        cloud.InputSamples += batch.InputSamples;
    }

    private static void ProcessRows(DepthView view, DepthView[] neighbours, int imageIndex, SKColor[] colours,
        Settings settings, int firstRow, int lastRow, CloudRowBatch batch, CancellationToken cancellation, int[]? acceleratedSupport)
    {
        var accepted = 0;
        var input = 0;
        Span<DenseSample> samples = batch.Samples;
        var minimumSine = Math.Sin(settings.CloudMinimumParallaxDegrees * Math.PI / 180);
        var minimumSineSquared = minimumSine * minimumSine;
        for (var y = firstRow; y < lastRow; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var offset = y * view.Map.Width;
            ReadOnlySpan<SKColor> rowColours = colours.AsSpan(offset, view.Map.Width);
            ReadOnlySpan<float> depths;
            if (view.Map.Samples == null)
            {
                depths = view.Map.Depth.AsSpan(offset, view.Map.Width);
            }
            else
            {
                var row = batch.DepthRow.AsSpan(0, view.Map.Width);
                view.Map.ReadDepth(offset, row);
                depths = row;
            }

            for (var x = 0; x < view.Map.Width; x++)
            {
                var depth = depths[x];
                if (!(depth > 0) || !float.IsFinite(depth))
                {
                    continue;
                }

                input++;
                var point = view.Point(x, y, depth);
                var referenceRay = point - view.Centre;
                var referenceLengthSquared = referenceRay.Dot(referenceRay);
                var support = acceleratedSupport?[offset + x] ?? 0;
                foreach (var other in acceleratedSupport == null ? neighbours : Array.Empty<DepthView>())
                {
                    var otherRay = point - other.Centre;
                    var cross = referenceRay.Cross(otherRay);
                    var sufficientParallax = cross.Dot(cross) >= minimumSineSquared * referenceLengthSquared * otherRay.Dot(otherRay);
                    if (!sufficientParallax)
                    {
                        continue;
                    }

                    var consistentDepth = other.TrySurfacePoint(point, settings.CloudDepthTolerance, out var surface, preserveDepthEdges: true);
                    if (consistentDepth && view.ReprojectsTo(surface, x, y, settings.CloudReprojectionTolerancePixels))
                    {
                        support++;
                    }
                }

                if (support < settings.CloudMinimumSupport)
                {
                    continue;
                }

                var colour = rowColours[x];
                samples[accepted++] = new DenseSample((float)point.X, (float)point.Y, (float)point.Z,
                    colour.Red, colour.Green, colour.Blue, imageIndex, (float)support / neighbours.Length);
            }
        }

        batch.Count = accepted;
        batch.InputSamples = input;
        batch.Rows = lastRow - firstRow;
    }
}
