using Echo.Geometry;
using Echo.Models;

namespace Echo.Fusion;

internal static class FusionRayCoverage
{
    public static PreparedFusionRay Prepare(DenseSample point, DepthView?[] sources, double relativeTolerance)
    {
        var finite = float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z);
        if (!finite)
        {
            throw new EchoException("The dense cloud contains a non-finite position.", 5);
        }

        var validSource = point.View >= 0 && point.View < sources.Length;
        if (!validSource || sources[point.View] is not { } view)
        {
            throw new EchoException("A dense cloud sample has no source depth view.", 5);
        }

        var world = new V3(point.X, point.Y, point.Z);
        var ray = world - view.Centre;
        var cameraDepth = CameraGeometry.Rotate(view.Inverse, ray).Z;
        var invalidRay = !(cameraDepth > 0) || !double.IsFinite(cameraDepth)
            || !(view.Focal > 0) || !double.IsFinite(view.Focal);
        if (invalidRay)
        {
            throw new EchoException("A dense cloud sample has an invalid source-camera ray.", 5);
        }

        var uncertainty = FusionDepthUncertainty.Radius(cameraDepth, view.Focal, relativeTolerance);
        var extent = ray * (uncertainty / cameraDepth);
        var longestAxis = Math.Max(Math.Abs(extent.X), Math.Max(Math.Abs(extent.Y), Math.Abs(extent.Z)));
        return new PreparedFusionRay(world, extent, longestAxis);
    }

    internal static int Steps(in PreparedFusionRay ray, double voxel, long limit)
    {
        var steps = Math.Ceiling(ray.LongestAxis / voxel);
        if (!double.IsFinite(steps) || steps > Math.Min(limit, int.MaxValue))
        {
            return 0;
        }

        return Math.Max(1, (int)steps);
    }

    public static bool Add(in PreparedFusionRay ray, double voxel, long limit, FusionGridBatch batch, CancellationToken cancellation)
    {
        var stepCount = Steps(ray, voxel, limit);
        if (stepCount == 0)
        {
            return false;
        }

        var step = ray.Extent / stepCount;
        // Retain the full accepted depth uncertainty, including negative cells.
        // A long loop uses Int64 to avoid overflow at the supported grid limit.
        for (long offset = -stepCount; offset <= stepCount; offset++)
        {
            if (offset % 4096 == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            batch.Add(Cell(ray.World + step * offset, voxel));
        }

        return true;
    }

    internal static Grid Cell(V3 sample, double voxel)
        => new(Coordinate(sample.X, voxel), Coordinate(sample.Y, voxel), Coordinate(sample.Z, voxel));

    private static int Coordinate(double value, double voxel)
    {
        var coordinate = Math.Floor(value / voxel);
        var outsideRange = !double.IsFinite(coordinate) || coordinate < int.MinValue + 2.0 || coordinate > int.MaxValue - 2.0;
        if (outsideRange)
        {
            throw new EchoException("Fusion coordinates exceed the supported grid range.", 5);
        }

        return (int)coordinate;
    }
}
