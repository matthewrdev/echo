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
        var photos = context.Images.ToDictionary(photo => photo.Id);
        var count = scene.Cameras.Count;
        var bytes = checked(16L * calibration.Width * calibration.Height);
        using var lease = context.Allocation?.Schedule("Rectify photographs", count, bytes, 4, context.Cancellation);
        var workers = lease?.Allocation.Workers ?? ResourceSizing.Workers(count, 4, bytesPerWorker: bytes, availableBytes: context.WorkingMemoryBytes);
        var options = new ParallelOptions { CancellationToken = context.Cancellation, MaxDegreeOfParallelism = workers };
        var hashes = new string[count];
        Parallel.For(0, count, options, index =>
        {
            var photo = photos[scene.Cameras[index].ImageId];
            var path = Path.Combine(directory, $"rectified-{index}.jpg");
            using var bitmap = SKBitmap.Decode(context.Store.PathFor(photo.Source)) ?? throw new EchoException("Unable to decode " + photo.Name);
            using var corrected = RadialImageMapping.Remap(bitmap, calibration, context.Cancellation);
            using var encoded = corrected.Encode(SKEncodedImageFormat.Jpeg, 98) ?? throw new EchoException("Unable to rectify " + photo.Name);
            hashes[index] = files.AtomicWrite(path, encoded.SaveTo) ?? files.HashFile(path);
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
