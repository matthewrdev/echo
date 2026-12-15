using Echo.Resources;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.SurfaceCompletion;

public sealed class PoissonSurfaceReconstructor : ISurfaceReconstructor
{
    private readonly IPoissonSurfaceCodec codec;
    private readonly IPoissonWorker worker;
    private readonly int maximumDepth;

    public PoissonSurfaceReconstructor(IPoissonSurfaceCodec codec, IPoissonWorker worker, int maximumDepth = 12)
    {
        this.codec = codec;
        this.worker = worker;
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumDepth, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumDepth, 12);
        this.maximumDepth = maximumDepth;
    }

    /// <summary>Completes a measured surface from oriented samples using the configured screened Poisson worker.</summary>
    /// <seealso href="https://hhoppe.com/proj/screenedpoisson/">Kazhdan and Hoppe (2013), screened Poisson reconstruction</seealso>
    public Surface Reconstruct(Surface measured, ReconstructionScene scene, double voxelSize,
        CancellationToken cancellation, Action<string>? progress = null, ProcessingMemoryTracker? memory = null, WorkBuffers? work = null,
        int depthLimit = 12)
    {
        cancellation.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(depthLimit, 5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(depthLimit, 12);
        if (!(voxelSize > 0) || !double.IsFinite(voxelSize))
        {
            throw new ArgumentOutOfRangeException(nameof(voxelSize));
        }

        using var sampleWork = work?.CreateScope();
        // Add interior constraints only on faces spanning several reconstruction
        // cells; already dense curved surfaces retain their original sampling.
        var samples = OrientedSurfaceSamples.BuildRecords(measured, scene, cancellation, sampleWork,
            interiorSampleEdgeThreshold: voxelSize * 3);
        if (samples.Count < 3)
        {
            throw new EchoException("Too few oriented samples for surface completion.", 5);
        }

        var minimum = samples[0].Position;
        var maximum = minimum;
        foreach (var sample in samples)
        {
            cancellation.ThrowIfCancellationRequested();
            var point = sample.Position;
            minimum = new V3(Math.Min(minimum.X, point.X), Math.Min(minimum.Y, point.Y), Math.Min(minimum.Z, point.Z));
            maximum = new V3(Math.Max(maximum.X, point.X), Math.Max(maximum.Y, point.Y), Math.Max(maximum.Z, point.Z));
        }

        var extent = maximum - minimum;
        var width = Math.Max(extent.X, Math.Max(extent.Y, extent.Z));
        var depth = Math.Clamp((int)Math.Ceiling(Math.Log2(Math.Max(width * 1.25 / voxelSize, 1))), 5, Math.Min(maximumDepth, depthLimit));
        var directory = Path.Combine(Path.GetTempPath(), "echo-poisson-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var input = Path.Combine(directory, "samples.bin");
            var output = Path.Combine(directory, "surface.bin");
            codec.WriteSamples(input, samples, cancellation);
            sampleWork?.Dispose();
            worker.Execute(input, output, depth, cancellation, progress, memory);
            return codec.Read(output, cancellation, work);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
