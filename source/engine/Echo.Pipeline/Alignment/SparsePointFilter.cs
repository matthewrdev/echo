using Echo.Geometry;
using Echo.Models;

namespace Echo.Pipeline.Alignment;

internal static class SparsePointFilter
{
    public static int Apply(ReconstructionScene scene, CancellationToken cancellation)
    {
        // Bundle adjustment writes one record per observation pair. Count each landmark once.
        if (scene.Bundle == null || scene.Points.Count < 100)
        {
            return 0;
        }

        var centres = scene.Cameras.ToDictionary(camera => camera.ImageId, camera => new V3(camera.Centre));
        var ranges = new Dictionary<V3, double>();
        var minimumSine = Math.Sin(.1 * Math.PI / 180);
        foreach (var point in scene.Points)
        {
            cancellation.ThrowIfCancellationRequested();
            var position = new V3(point.Position);
            if (!centres.TryGetValue(point.ImageA, out var first) || !centres.TryGetValue(point.ImageB, out var second))
            {
                continue;
            }

            var a = position - first;
            var b = position - second;
            // At least one observation pair must triangulate with at least 0.1 degrees of parallax.
            if (a.Unit.Cross(b.Unit).Length >= minimumSine)
            {
                ranges.TryAdd(position, Math.Min(a.Length, b.Length));
            }
        }

        if (ranges.Count < 100)
        {
            return 0;
        }

        // Use the median range so distant points cannot inflate the neighbourhood radius.
        var radius = ranges.Values.Order().ElementAt(ranges.Count / 2) * .075;
        var cells = new Dictionary<V3, List<V3>>();
        foreach (var position in ranges.Keys)
        {
            var key = Cell(position, radius);
            if (!cells.TryGetValue(key, out var bucket))
            {
                bucket = [];
                cells.Add(key, bucket);
            }

            bucket.Add(position);
        }

        var supported = new HashSet<V3>();
        foreach (var position in ranges.Keys)
        {
            cancellation.ThrowIfCancellationRequested();
            if (HasNeighbours(position, radius, cells))
            {
                supported.Add(position);
            }
        }

        // Sparse or disconnected captures may not have enough density for this test.
        if (supported.Count < ranges.Count / 2)
        {
            return 0;
        }

        var kept = scene.Points.Where(point => supported.Contains(new V3(point.Position))).ToList();
        var removed = scene.Points.Count - kept.Count;
        scene.Points = kept;
        return removed;
    }

    private static V3 Cell(V3 point, double radius)
    {
        return new V3(Math.Floor(point.X / radius), Math.Floor(point.Y / radius), Math.Floor(point.Z / radius));
    }

    private static bool HasNeighbours(V3 point, double radius, Dictionary<V3, List<V3>> cells)
    {
        var key = Cell(point, radius);
        var count = 0;
        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                for (var z = -1; z <= 1; z++)
                {
                    if (!cells.TryGetValue(key + new V3(x, y, z), out var bucket))
                    {
                        continue;
                    }

                    foreach (var other in bucket)
                    {
                        if (point != other && (point - other).Length <= radius)
                        {
                            count++;
                            if (count >= 3)
                            {
                                return true;
                            }
                        }
                    }
                }
            }
        }

        return false;
    }
}
