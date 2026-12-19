using Echo.Models;

namespace Echo.SceneSemantics;

public static class ObjectMaskProjection
{
    public static IReadOnlyList<ExclusionRegion> Suggest(Photo photo, SceneObjectMask mask, IEnumerable<CloudPoint> points)
    {
        if (photo.Width < 1 || photo.Height < 1)
        {
            throw new InvalidDataException("The source photograph has invalid dimensions.");
        }

        var labels = Components(mask);
        var groups = new Dictionary<int, List<double[]>>();
        foreach (var point in points)
        {
            var pixel = point.ImageA == photo.Id ? point.PixelA : point.ImageB == photo.Id ? point.PixelB : null;
            var valid = pixel?.Length == 2 && point.Position.Length == 3;
            if (!valid || !point.Position.All(double.IsFinite))
            {
                continue;
            }

            var insideWidth = pixel![0] >= 0 && pixel[0] < photo.Width;
            var insideHeight = pixel[1] >= 0 && pixel[1] < photo.Height;
            if (!insideWidth || !insideHeight)
            {
                continue;
            }

            var x = (int)(pixel[0] / photo.Width * mask.Width);
            var y = (int)(pixel[1] / photo.Height * mask.Height);
            var group = labels[y * mask.Width + x];
            if (group == 0)
            {
                continue;
            }

            if (!groups.TryGetValue(group, out var positions))
            {
                positions = [];
                groups[group] = positions;
            }

            positions.Add(point.Position);
        }

        return groups.Values.Select(Box).OfType<ExclusionRegion>().Take(16).ToList();
    }

    private static int[] Components(SceneObjectMask mask)
    {
        var result = new int[mask.Labels.Length];
        var pending = new Queue<int>();
        for (var start = 0; start < result.Length; start++)
        {
            var label = mask.Labels[start];
            if (label == 0 || result[start] != 0)
            {
                continue;
            }

            Add(start);
            while (pending.TryDequeue(out var index))
            {
                var x = index % mask.Width;
                if (x > 0)
                {
                    Add(index - 1);
                }

                if (x + 1 < mask.Width)
                {
                    Add(index + 1);
                }

                Add(index - mask.Width);
                Add(index + mask.Width);
            }

            void Add(int index)
            {
                var valid = index >= 0 && index < result.Length;
                var unvisited = valid && result[index] == 0;
                if (unvisited && mask.Labels[index] == label)
                {
                    result[index] = start + 1;
                    pending.Enqueue(index);
                }
            }
        }

        return result;
    }

    private static ExclusionRegion? Box(List<double[]> positions)
    {
        // A sparse track can be recorded in several camera pairs. Count it only once.
        var points = positions.DistinctBy(point => new { X = point[0], Y = point[1], Z = point[2] }).ToArray();
        if (points.Length < 5)
        {
            return null;
        }

        var centre = new double[3];
        var size = new double[3];
        for (var axis = 0; axis < 3; axis++)
        {
            var ordered = points.Select(point => point[axis]).Order().ToArray();
            var trim = ordered.Length / 10;
            var low = ordered[trim];
            var high = ordered[^(trim + 1)];
            centre[axis] = low + (high - low) / 2;
            size[axis] = high - low;
        }

        var padding = size.Max() * 0.1;
        if (padding <= 0 || !double.IsFinite(padding))
        {
            return null;
        }

        return new ExclusionRegion
        {
            Mode = CropRegionMode.Exclude,
            CentreX = centre[0],
            CentreY = centre[1],
            CentreZ = centre[2],
            Width = size[0] + padding,
            Height = size[1] + padding,
            Depth = size[2] + padding
        };
    }
}
