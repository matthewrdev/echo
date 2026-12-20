using System.Numerics;
using System.Runtime.CompilerServices;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Fusion;

internal static class FusionGridProbe
{
    public static long MemoryBytes(int count) => count * (long)Unsafe.SizeOf<PreparedFusionRay>();

    public static long SurveyMemoryBytes(int rayCount, int workers)
    {
        // At most 65,536 footprint samples and 8,191 axis samples.
        var count = rayCount + 73728L + FusionGridSurvey.BlockSize * workers;
        return count * Unsafe.SizeOf<DenseSample>() + 4096;
    }

    public static int BitmapWords(long limit, int sampleCount)
    {
        // Aim for eight bits per allowed cell, capped at 256 MiB and
        // proportional to the evidence available on smaller clouds.
        var target = Math.Min(limit / 8, sampleCount * 32);
        return (int)BitOperations.RoundUpToPowerOf2((uint)target);
    }

    public static int SampleCount(int points, long memoryBudget)
    {
        var affordable = memoryBudget / 32 / Unsafe.SizeOf<PreparedFusionRay>();
        return points < 131072 ? 0 : (int)Math.Min(affordable, Math.Min(1048576, points / 8));
    }

    public static PreparedFusionRay[] Sample(DenseCloudData cloud, DepthView?[] sources, double tolerance,
        int count, CancellationToken cancellation, PreparedFusionRay[]? previous = null)
    {
        var stride = previous == null ? 0 : count / previous.Length;
        if (previous != null && (stride == 0 || count % previous.Length != 0))
        {
            throw new ArgumentException("Expanded sample must contain every previous ray.", nameof(count));
        }

        var samples = new PreparedFusionRay[count];
        for (var index = 0; index < count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (previous != null && index % stride == 0)
            {
                samples[index] = previous[index / stride];
                continue;
            }

            var point = cloud.Samples[(int)(index * (long)cloud.Samples.Count / count)];
            samples[index] = FusionRayCoverage.Prepare(point, sources, tolerance);
        }

        return samples;
    }

    public static bool Exceeds(PreparedFusionRay[] sample, double voxel, long limit,
        FusionGridPlanningOptions options, CancellationToken cancellation, WorkBuffers? work)
    {
        // Every sampled position contributes at most a 4 x 4 x 4 halo.
        // Skip sorting if even completely disjoint halos cannot reject this
        // spacing. This never establishes that the full cloud fits.
        long remaining = limit / 64;
        foreach (ref readonly var ray in sample.AsSpan())
        {
            cancellation.ThrowIfCancellationRequested();
            var steps = Math.Max(1, Math.Ceiling(ray.LongestAxis / voxel));
            if (!double.IsFinite(steps) || steps > int.MaxValue)
            {
                return true;
            }

            remaining -= 2L * (long)steps + 1;
            if (remaining < 0)
            {
                return FusionCandidatePlanner.Exceeds(sample, voxel, limit, options, cancellation, work);
            }
        }

        return false;
    }
}
