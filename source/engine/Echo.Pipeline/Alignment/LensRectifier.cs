using System.Diagnostics;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Resources;
using SkiaSharp;

namespace Echo.Pipeline.Alignment;

public sealed class LensRectifier : ILensRectifier
{
    private readonly IFileOperations files;

    public LensRectifier(IFileOperations files)
    {
        this.files = files;
    }

    public void Rectify(RunContext context, string directory, ReconstructionScene scene, LensCalibration calibration)
    {
        context.Trace.EndOperation();
        context.Trace.Operation(new OperationProgress("Rectify photographs", "Applying shared lens calibration"));
        var photos = context.Images.ToDictionary(photo => photo.Id);
        var count = scene.Cameras.Count;
        var bytes = checked(16L * calibration.Width * calibration.Height);
        var available = context.Allocation?.AvailableBytes ?? context.WorkingMemoryBytes;
        var mapBytes = checked(24L * calibration.Width * calibration.Height);
        const int limit = 6;
        var shared = available >= mapBytes + bytes * limit && mapBytes <= int.MaxValue ? mapBytes : 0;
        using var lease = context.Allocation?.Schedule("Rectify photographs", count, bytes, limit, context.Cancellation, sharedBytes: shared);
        var workers = lease?.Allocation.Workers ?? ResourceSizing.Workers(count, limit, bytesPerWorker: bytes, availableBytes: available - shared);
        var mapping = shared == 0 ? null : RadialImageMapping.Prepare(calibration, context.Cancellation);
        var options = new ParallelOptions { CancellationToken = context.Cancellation, MaxDegreeOfParallelism = workers };
        var hashes = new string[count];
        Parallel.For(0, count, options, index =>
        {
            var photo = photos[scene.Cameras[index].ImageId];
            var path = Path.Combine(directory, $"rectified-{index}.jpg");
            var start = Stopwatch.GetTimestamp();
            using var bitmap = SKBitmap.Decode(context.Store.PathFor(photo.Source)) ?? throw new EchoException("Unable to decode " + photo.Name);
            var decoded = Stopwatch.GetTimestamp();
            using var corrected = RadialImageMapping.Remap(bitmap, calibration, context.Cancellation, mapping);
            var remapped = Stopwatch.GetTimestamp();
            using var encoded = corrected.Encode(SKEncodedImageFormat.Jpeg, 98) ?? throw new EchoException("Unable to rectify " + photo.Name);
            var encodedAt = Stopwatch.GetTimestamp();
            hashes[index] = files.AtomicWrite(path, encoded.SaveTo) ?? files.HashFile(path);
            var saved = Stopwatch.GetTimestamp();
            context.Trace.Measurement("Rectify decode", Stopwatch.GetElapsedTime(start, decoded).TotalMilliseconds, "ms");
            context.Trace.Measurement("Rectify remap", Stopwatch.GetElapsedTime(decoded, remapped).TotalMilliseconds, "ms");
            context.Trace.Measurement("Rectify encode", Stopwatch.GetElapsedTime(remapped, encodedAt).TotalMilliseconds, "ms");
            context.Trace.Measurement("Rectify save", Stopwatch.GetElapsedTime(encodedAt, saved).TotalMilliseconds, "ms");
        });

        for (var i = 0; i < count; i++)
        {
            var camera = scene.Cameras[i];
            camera.FocalPixels = calibration.RectifiedFocalPixels;
            calibration.ImageIds.Add(camera.ImageId);
            calibration.SourceHashes.Add(camera.ImageId, hashes[i]);
        }

        foreach (var point in scene.Points)
        {
            point.PixelA = calibration.Rectify(point.PixelA);
            point.PixelB = calibration.Rectify(point.PixelB);
        }

        files.AtomicJson(Path.Combine(directory, "calibration.json"), calibration);
    }
}
