using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Boundary;

internal static class BoundaryEvidence
{
    public static IList<byte> Classify(SurfaceGeometryReader reader, int count, BoundaryProjection frame,
        SurfaceTopology topology, IReadOnlyList<DepthView> views, double tolerance, double voxel,
        BoundaryTrimMode mode, CancellationToken cancellation, WorkBuffers? work)
    {
        var aggressive = mode == BoundaryTrimMode.Aggressive;
        var primary = new BoundaryFootprint(frame, reader, count, 15, cancellation);
        var left = new BoundaryFootprint(frame.Tilt(-.23), reader, count, 12, cancellation);
        var right = new BoundaryFootprint(frame.Tilt(.23), reader, count, 18, cancellation);
        IList<byte> flags = work?.Filled(count, (byte)0, new ByteRecordCodec(), cancellation) ?? new byte[count];
        var edge = aggressive ? 14 : 8;
        var totalArea = 0d;
        var supportedArea = 0d;
        var observedArea = 0d;
        for (var i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Triangle(reader.Face(i));
            var centre = (face.A + face.B + face.C) / 3;
            var area = (face.B - face.A).Cross(face.C - face.A).Length;
            totalArea += area;
            var clearance = Median(primary.Clearance(centre), left.Clearance(centre), right.Clearance(centre));
            var reach = Median(primary.Reach(centre, 15), left.Reach(centre, 12), right.Reach(centre, 18));
            if (clearance > edge && reach <= .15)
            {
                continue;
            }

            var state = clearance <= edge ? BoundaryFaceFlags.Fringe : (byte)0;
            if (reach > .15)
            {
                state |= BoundaryFaceFlags.Branch;
                if (reach > (aggressive ? 1.05 : 1.5))
                {
                    state |= BoundaryFaceFlags.Tip;
                }
            }

            observedArea += area;
            if (HasSupport(centre, views, tolerance, voxel))
            {
                state |= BoundaryFaceFlags.Supported;
                supportedArea += area;
            }

            flags[i] = state;
        }

        // An uncalibrated or almost empty set of depth maps cannot distinguish
        // a sparse fringe from a poorly observed subject.
        if (supportedArea <= .05 * observedArea)
        {
            return flags;
        }

        IList<int> queue = work?.Filled(count, 0, new IntRecordCodec(), cancellation) ?? new int[count];
        for (var index = 0; index < count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if ((flags[index] & (BoundaryFaceFlags.Branch | BoundaryFaceFlags.Visited)) == BoundaryFaceFlags.Branch)
            {
                MarkBranch(index, flags, queue, topology.Neighbours, reader, totalArea, aggressive, cancellation);
            }

            if ((flags[index] & (BoundaryFaceFlags.Fringe | BoundaryFaceFlags.Supported)) != BoundaryFaceFlags.Fringe)
            {
                continue;
            }

            var supportedNeighbour = false;
            for (var j = 0; j < 3; j++)
            {
                var next = topology.Neighbours[index * 3 + j];
                supportedNeighbour |= next >= 0 && (flags[next] & BoundaryFaceFlags.Supported) != 0;
            }

            if (!supportedNeighbour || aggressive)
            {
                flags[index] |= BoundaryFaceFlags.Remove;
            }
        }

        BoundaryCut.Regularize(reader, topology, flags, frame.Span, aggressive ? 1.8 : 2.8, cancellation, work);
        return flags;
    }

    private static double Median(double a, double b, double c) =>
        Math.Max(Math.Min(a, b), Math.Min(c, Math.Max(a, b)));

    private static bool HasSupport(V3 point, IReadOnlyList<DepthView> views, double tolerance, double voxel)
    {
        var support = 0;
        foreach (var view in views)
        {
            var hit = view.Observe(point, tolerance);
            if (!hit.IsValid)
            {
                continue;
            }

            var radius = Math.Max(3 * voxel, hit.CameraDepth * tolerance);
            if (Math.Abs(hit.Distance) <= radius && ++support >= 2)
            {
                return true;
            }
        }

        return false;
    }

    private static void MarkBranch(int start, IList<byte> flags, IList<int> queue, IList<int> neighbours,
        SurfaceGeometryReader reader, double totalArea, bool aggressive, CancellationToken cancellation)
    {
        flags[start] |= BoundaryFaceFlags.Visited;
        queue[0] = start;
        var length = 1;
        var area = 0d;
        var supported = 0d;
        var tip = false;
        for (var index = 0; index < length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var current = queue[index];
            var face = reader.Triangle(reader.Face(current));
            var size = (face.B - face.A).Cross(face.C - face.A).Length;
            area += size;
            tip |= (flags[current] & BoundaryFaceFlags.Tip) != 0;
            if ((flags[current] & BoundaryFaceFlags.Supported) != 0)
            {
                supported += size;
            }

            for (var edge = 0; edge < 3; edge++)
            {
                var next = neighbours[3 * current + edge];
                if (next >= 0 && (flags[next] & (BoundaryFaceFlags.Branch | BoundaryFaceFlags.Visited)) == BoundaryFaceFlags.Branch)
                {
                    flags[next] |= BoundaryFaceFlags.Visited;
                    queue[length++] = next;
                }
            }
        }

        var weak = supported < area * (aggressive ? .40 : .25);
        var peripheral = tip && area < totalArea * (aggressive ? .12 : .06);
        if (weak && peripheral)
        {
            for (var i = 0; i < length; i++)
            {
                flags[queue[i]] |= BoundaryFaceFlags.Remove;
            }
        }
    }
}
