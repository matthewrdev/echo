using System.Numerics;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Records;

namespace Echo.Fusion;

// A bit represents a position within a 4x4x4 block. Different blocks may
// hash to the same word, but the same cell always sets the same bit.
// Collisions can only reduce the count. This can prove a grid too large,
// never that it fits. The accepted grid still uses every original ray.
internal sealed class FusionHaloProbe
{
    // Linear hashing makes a neighbour's hash the same whether it was
    // reached by splitting a halo or by starting in that block.
    private const uint xStride = 0x9e3779b1u;
    private const uint yStride = 0x85ebca6bu;
    private const uint zStride = 0xc2b2ae35u;
    private readonly long[] blocks;

    public FusionHaloProbe(int words)
    {
        if (!BitOperations.IsPow2(words))
        {
            throw new ArgumentOutOfRangeException(nameof(words));
        }

        blocks = new long[words];
    }

    public long Count(PreparedFusionRay[] rays, double voxel, long limit, int workers, CancellationToken cancellation)
    {
        Array.Clear(blocks);
        long total = 0;
        const int batch = 1024;
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
        Parallel.For(0, (rays.Length + batch - 1) / batch, options, (block, loop) =>
        {
            var end = Math.Min(rays.Length, (block + 1) * batch);
            long added = 0;
            for (var index = block * batch; index < end; index++)
            {
                added += MarkRay(rays[index], voxel, limit, cancellation);
            }

            if (Interlocked.Add(ref total, added) > limit)
            {
                loop.Stop();
            }
        });
        return total;
    }

    // For a near miss, add short, uniformly spaced runs of real cloud
    // points to the same bitmap. No second set of prepared rays is kept.
    public long Extend(long total, DenseCloudData cloud, DepthView?[] sources, double tolerance,
        double voxel, long limit, int workers, CancellationToken cancellation, bool surveyed = false)
    {
        const int size = 128;
        var count = surveyed ? cloud.Samples.Count / size : Math.Min(131072, cloud.Samples.Count / (size * 4));
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
        Parallel.For(0, count, options, (block, loop) =>
        {
            var start = surveyed ? block * size : (int)((block * 2L + 1) * cloud.Samples.Count / (2 * count));
            Span<DenseSample> points = stackalloc DenseSample[size];
            RecordListOperations.Read(cloud.Samples, start, points);
            long added = 0;
            foreach (ref readonly var point in points)
            {
                var ray = FusionRayCoverage.Prepare(point, sources, tolerance);
                added += MarkRay(ray, voxel, limit, cancellation);
            }

            if (Interlocked.Add(ref total, added) > limit)
            {
                loop.Stop();
            }
        });
        return total;
    }

    private long MarkRay(in PreparedFusionRay ray, double voxel, long limit, CancellationToken cancellation)
    {
        var steps = FusionRayCoverage.Steps(ray, voxel, limit);
        if (steps == 0)
        {
            return limit + 1;
        }

        var step = ray.Extent / steps;
        long added = 0;
        for (long offset = -steps; offset <= steps; offset++)
        {
            if ((offset & 4095) == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            added += Mark(FusionRayCoverage.Cell(ray.World + step * offset, voxel));
        }

        return added;
    }

    private int Mark(Grid cell)
    {
        // The inclusive [cell - 1, cell + 2] halo intersects at most
        // two blocks per axis. Split a full word at each block boundary.
        var x = cell.X - 1;
        var y = cell.Y - 1;
        var z = cell.Z - 1;
        var left = (0xfUL << (x & 3) & 0xf) * 0x1111111111111111UL;
        var top = (0xffffUL << ((y & 3) * 4) & 0xffff) * 0x0001000100010001UL;
        var front = ulong.MaxValue << ((z & 3) * 16);
        var hash = unchecked((uint)(x >> 2) * xStride + (uint)(y >> 2) * yStride + (uint)(z >> 2) * zStride);
        var added = MarkColumn(hash, left & top, front);
        if (left != ulong.MaxValue)
        {
            added += MarkColumn(hash + xStride, ~left & top, front);
        }

        if (top != ulong.MaxValue)
        {
            added += MarkColumn(hash + yStride, left & ~top, front);
            if (left != ulong.MaxValue)
            {
                added += MarkColumn(hash + xStride + yStride, ~left & ~top, front);
            }
        }

        return added;
    }

    private int MarkColumn(uint hash, ulong column, ulong front)
    {
        var added = Set(hash, column & front);
        return front == ulong.MaxValue ? added : added + Set(hash + zStride, column & ~front);
    }

    private int Set(uint hash, ulong mask)
    {
        ref var block = ref blocks[(int)((hash ^ (hash >> 16)) & (uint)(blocks.Length - 1))];
        if (((ulong)Volatile.Read(ref block) & mask) == mask)
        {
            return 0;
        }

        var previous = (ulong)Interlocked.Or(ref block, (long)mask);
        return BitOperations.PopCount(mask & ~previous);
    }
}
