using System.Runtime.CompilerServices;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Fusion;

internal static class FusionGridProbe
{
    public static long MemoryBytes(int count) => SampleCount(count) * (long)Unsafe.SizeOf<DenseSample>();

    private static int SampleCount(int count) => count < 131072 ? 0 : Math.Min(1048576, count / 8);

    public static DenseCloudData? Sample(DenseCloudData cloud, CancellationToken cancellation)
    {
        var count = SampleCount(cloud.Samples.Count);
        if (count == 0)
        {
            return null;
        }

        var samples = new DenseSample[count];
        for (var index = 0; index < count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            samples[index] = cloud.Samples[(int)(index * (long)cloud.Samples.Count / count)];
        }

        return new DenseCloudData { ImageIds = cloud.ImageIds, Samples = samples };
    }

    public static bool Exceeds(DenseCloudData sample, DepthView?[] sources, double tolerance, double voxel,
        long limit, FusionGridPlanningOptions options, CancellationToken cancellation, WorkBuffers? work)
    {
        using var scratch = work?.CreateScope();
        // This is an exact subset, including its extraction halo. It can prove
        // an attempt cannot fit, but can never establish that the full grid fits.
        var grid = FusionCandidatePlanner.Build(sample, sources, tolerance, voxel, limit, options,
            cancellation, scratch, new FusionPlanningProgress(null));
        return grid == null;
    }
}
