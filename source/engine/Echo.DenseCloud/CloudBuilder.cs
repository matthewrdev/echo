using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Echo.Compute;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Models;
using Echo.Projects;
using Echo.Storage.Artifacts;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage;
using SkiaSharp;

namespace Echo.DenseCloud;

public sealed class CloudBuilder : ICloudBuilder
{
    private readonly IRasterImageService rasterImageService;
    private readonly ICloudExecutionPlanner executionPlanner;
    private readonly IArtifactWriteObserver writes;
    private readonly IComputeService? compute;
    private readonly IWorkPacing? pacing;

    public CloudBuilder(IRasterImageService rasterImageService, ICloudExecutionPlanner executionPlanner, IArtifactWriteObserver writes, IComputeService? compute = null, IWorkPacing? pacing = null)
    {
        this.pacing = pacing;
        this.rasterImageService = rasterImageService;
        this.executionPlanner = executionPlanner;
        this.writes = writes;
        this.compute = compute;
    }

    /// <summary>Unprojects depth samples, checks cross-view support and builds coloured points with source provenance.</summary>
    public DenseCloudData Build(IProjectPaths store,
        ProjectData project,
        ReconstructionScene scene,
        IReadOnlyList<DepthMap> maps,
        CancellationToken cancellation,
        Action<DenseCloudProgress>? progress = null,
        Action<DenseCloudReport>? preview = null, IList<DenseSample>? samples = null, Func<bool>? previewRequested = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var photos = new Dictionary<string, Photo>(project.Images.Count, StringComparer.Ordinal);
        foreach (var photo in project.Images)
        {
            photos.Add(photo.Id, photo);
        }

        var cameras = new Dictionary<string, CameraPose>(scene.Cameras.Count, StringComparer.Ordinal);
        foreach (var camera in scene.Cameras)
        {
            cameras.Add(camera.ImageId, camera);
        }

        var views = new DepthView[maps.Count];
        var cloud = new DenseCloudData { Samples = samples ?? [] };
        cloud.ImageIds.EnsureCapacity(maps.Count);
        var totalRows = 0;
        var maximumWidth = 1;
        var maximumHeight = 1;
        for (var index = 0; index < maps.Count; index++)
        {
            var map = maps[index];
            views[index] = new DepthView(photos[map.ImageId], cameras[map.ImageId], map);
            cloud.ImageIds.Add(map.ImageId);
            totalRows += map.Height;
            maximumWidth = Math.Max(maximumWidth, map.Width);
            maximumHeight = Math.Max(maximumHeight, map.Height);
        }

        var neighbours = new DepthView[views.Length][];
        for (var index = 0; index < views.Length; index++)
        {
            neighbours[index] = SelectNeighbours(views, index, project.Settings.CloudNeighbours);
        }

        using var supportWorkspace = new CloudSupportWorkspace(compute, project.Settings, views);
        var plan = executionPlanner.Plan(project.Settings, maximumWidth, maximumHeight);
        var rowScratch = plan.MaximumScratchBytes / plan.Workers;
        using var lease = compute?.Resources?.Schedule("Dense cloud", maximumHeight, rowScratch, plan.Workers, cancellation);
        if (lease != null)
        {
            plan = plan with
            {
                Workers = lease.Allocation.Workers
            };
            compute?.Resources?.Measure("Cloud batch", plan.RowsPerBatch, "rows");
        }

        var batches = new CloudRowBatch[plan.Workers];
        var previewSamples = preview == null ? null : new CloudPreviewSampler();
        var status = new CloudBuildProgress(views.Length, totalRows, progress, preview,
            cloud => previewSamples?.Report(cloud) ?? Report(cloud), previewRequested);
        var options = new ParallelOptions { MaxDegreeOfParallelism = plan.Workers, CancellationToken = cancellation };
        try
        {
            for (var slot = 0; slot < batches.Length; slot++)
            {
                batches[slot] = new CloudRowBatch(maximumWidth * plan.RowsPerBatch, maximumWidth);
            }

            if (views.Length > 0)
            {
                supportWorkspace.Begin(views[0], neighbours[0], cancellation);
            }

            for (var index = 0; index < views.Length; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var view = views[index];
                using var original = SKBitmap.Decode(store.PathFor(photos[view.Map.ImageId].Source));
                var colours = rasterImageService.ResizePixels(original, view.Map.Width);
                if (colours.Width != view.Map.Width || colours.Height != view.Map.Height)
                {
                    throw new EchoException($"Depth-map dimensions do not match the source photograph: {photos[view.Map.ImageId].Name}.", 5);
                }

                var support = supportWorkspace.Complete(cancellation);
                if (index + 1 < views.Length)
                {
                    supportWorkspace.Begin(views[index + 1], neighbours[index + 1], cancellation);
                }

                ProcessImage(view, neighbours[index], index, colours.Pixels, project.Settings, plan, batches, cloud, status, options, previewSamples, support);
            }
        }
        finally
        {
            foreach (var batch in batches)
            {
                batch?.Dispose();
            }
        }

        if (cloud.Samples.Count < 30)
        {
            throw new EchoException("Fewer than 30 depth samples agree between views. Inspect alignment and depth before meshing.", 5);
        }

        return cloud;
    }

    private DepthView[] SelectNeighbours(DepthView[] views, int imageIndex, int limit)
    {
        var count = Math.Min(limit, Math.Max(0, views.Length - 1));
        var result = new DepthView[count];
        var distances = new double[count];
        var filled = 0;
        for (var candidate = 0; candidate < views.Length; candidate++)
        {
            if (candidate == imageIndex)
            {
                continue;
            }

            var distance = (views[candidate].Centre - views[imageIndex].Centre).Length;
            var position = filled;
            while (position > 0 && distance.CompareTo(distances[position - 1]) < 0)
            {
                position--;
            }

            if (position >= count)
            {
                continue;
            }

            for (var move = Math.Min(filled, count - 1); move > position; move--)
            {
                distances[move] = distances[move - 1];
                result[move] = result[move - 1];
            }

            distances[position] = distance;
            result[position] = views[candidate];
            filled = Math.Min(count, filled + 1);
        }

        return result;
    }

    private void ProcessImage(DepthView view, DepthView[] neighbours, int imageIndex, SKColor[] colours,
        Settings settings, CloudExecutionPlan plan, CloudRowBatch[] batches, DenseCloudData cloud,
        CloudBuildProgress status, ParallelOptions options, CloudPreviewSampler? previewSamples, int[]? support)
    {
        var waveRows = plan.Workers * plan.RowsPerBatch;
        for (var firstRow = 0; firstRow < view.Map.Height; firstRow += waveRows)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            pacing?.Checkpoint(options.CancellationToken);
            options.MaxDegreeOfParallelism = pacing?.LimitWorkers(plan.Workers) ?? plan.Workers;
            var activeBatches = Math.Min(plan.Workers, (view.Map.Height - firstRow + plan.RowsPerBatch - 1) / plan.RowsPerBatch);
            Parallel.For(0, activeBatches, options, slot =>
            {
                var start = firstRow + slot * plan.RowsPerBatch;
                var end = Math.Min(view.Map.Height, start + plan.RowsPerBatch);
                ProcessRows(view, neighbours, imageIndex, colours, settings, start, end, batches[slot], options.CancellationToken, support);
            });
            options.CancellationToken.ThrowIfCancellationRequested();
            var completedRows = 0;
            for (var slot = 0; slot < activeBatches; slot++)
            {
                var batch = batches[slot];
                var accepted = batch.Samples.AsSpan(0, batch.Count);
                if (cloud.Samples is PagedList<DenseSample> paged)
                {
                    paged.AddRange(accepted);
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
                completedRows += batch.Rows;
            }
            // Only the caller merges samples and invokes callbacks. Workers never
            // mutate the cloud, so previews observe complete, ordered batches.
            var finished = firstRow + completedRows == view.Map.Height;
            status.Advance(view.Map.ImageId, imageIndex, completedRows, finished, cloud);
        }
    }

    private void ProcessRows(DepthView view, DepthView[] neighbours, int imageIndex, SKColor[] colours,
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

    public DenseCloudReport Report(DenseCloudData cloud)
    {
        var report = new DenseCloudReport
        {
            InputSamples = cloud.InputSamples,
            RetainedSamples = cloud.Samples.Count,
            ImageIds = cloud.ImageIds
        };
        var stride = Math.Max(1, cloud.Samples.Count / 40000);
        for (var i = 0; i < cloud.Samples.Count; i += stride)
        {
            var p = cloud.Samples[i];
            report.Preview.Add(new CloudPoint
            {
                Position = [p.X, p.Y, p.Z],
                ImageA = cloud.ImageIds[p.View],
                Error = 1 - p.Confidence,
                Colour = [p.Red, p.Green, p.Blue]
            });
        }

        return report;
    }

    public void Write(string path, DenseCloudData cloud)
    {
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan);
        using var stream = new ChecksummedWriteStream(output);
        stream.Write(Encoding.ASCII.GetBytes($"ply\nformat binary_little_endian 1.0\nelement vertex {cloud.Samples.Count}\nproperty float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nproperty int view\nproperty float confidence\nend_header\n"));
        if (cloud.Samples is PagedList<DenseSample> paged && paged.Codec is DenseRecordCodec)
        {
            paged.CopyEncodedRecordsTo(stream);
        }
        else
        {
            WriteSamples(stream, cloud.Samples);
        }

        output.Flush(true);
        var checksum = stream.CompleteChecksum();
        if (checksum != null)
        {
            writes.Record(path, checksum);
        }
    }

    private void WriteSamples(Stream stream, IList<DenseSample> samples)
    {
        var codec = new DenseRecordCodec();
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            var capacity = buffer.Length / codec.Size;
            for (var start = 0; start < samples.Count;)
            {
                var count = Math.Min(capacity, samples.Count - start);
                for (var index = 0; index < count; index++)
                {
                    codec.Encode(samples[start + index], buffer.AsSpan(index * codec.Size, codec.Size));
                }

                stream.Write(buffer.AsSpan(0, count * codec.Size));
                start += count;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public void Stream(string path, DenseCloudReport report, Action<DenseSample[], int> block, CancellationToken cancellation)
    {
        const int blockSamples = 1 << 20;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        var count = ReadHeader(stream, report);
        var codec = new DenseRecordCodec();
        var bytes = new byte[blockSamples * codec.Size];
        var samples = new DenseSample[blockSamples];
        var remaining = count;
        while (remaining > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var length = Math.Min(blockSamples, remaining);
            stream.ReadExactly(bytes, 0, length * codec.Size);
            for (var index = 0; index < length; index++)
            {
                samples[index] = codec.Decode(bytes.AsSpan(index * codec.Size, codec.Size));
            }

            block(samples, length);
            remaining -= length;
        }
    }

    public DenseCloudData Read(string path, DenseCloudReport report, BulkDataSession? session = null)
    {
        using var stream = File.OpenRead(path);
        var count = ReadHeader(stream, report);
        using var reader = new BinaryReader(stream);
        var cloud = new DenseCloudData
        {
            ImageIds = report.ImageIds,
            InputSamples = report.InputSamples
        };
        if (session != null)
        {
            cloud.Samples = session.Open(path, new DenseRecordCodec(), offset: stream.Position, count: count);
            return cloud;
        }

        if (cloud.Samples is List<DenseSample> samples)
        {
            samples.EnsureCapacity(count);
        }

        for (var i = 0; i < count; i++)
        {
            cloud.Samples.Add(new DenseSample(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadInt32(), reader.ReadSingle()));
        }

        return cloud;
    }

    private int ReadHeader(Stream stream, DenseCloudReport report)
    {
        var line = new StringBuilder();
        var count = 0;
        while (stream.Position < stream.Length)
        {
            var value = stream.ReadByte();
            if (value < 0)
            {
                break;
            }

            if (value != 10)
            {
                line.Append((char)value);
                continue;
            }

            var text = line.ToString();
            line.Clear();
            if (text.StartsWith("element vertex ", StringComparison.Ordinal))
            {
                count = int.Parse(text[15..], CultureInfo.InvariantCulture);
            }

            if (text == "end_header")
            {
                break;
            }
        }

        if (count != report.RetainedSamples || stream.Length - stream.Position != count * 23L)
        {
            throw new EchoException("Invalid dense cloud checkpoint.");
        }

        return count;
    }

}
