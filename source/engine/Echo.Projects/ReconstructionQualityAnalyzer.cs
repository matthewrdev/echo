using Echo.Geometry;
using Echo.Models;

namespace Echo.Projects;

public static class ReconstructionQualityAnalyzer
{
    public static void AddAlignmentWarning(ProjectData project, ReconstructionScene scene, List<string> warnings)
    {
        var enabled = project.Images.Where(photo => photo.Enabled).Select(photo => photo.Id).ToHashSet();
        var registered = scene.Cameras.Select(camera => camera.ImageId).Distinct().Count(enabled.Contains);
        if (enabled.Count > 0 && registered < enabled.Count / 2.0)
        {
            warnings.Add($"Weak alignment: {registered:N0} of {enabled.Count:N0} enabled photos registered. Depth and Cloud cover only the registered views.");
        }
    }

    public static QualityStatistics Analyze(ProjectData project, ReconstructionScene scene)
    {
        var photos = project.Images.Where(photo => photo.Enabled && !photo.Discarded).ToDictionary(photo => photo.Id);
        var cameras = scene.Cameras.Where(camera => photos.ContainsKey(camera.ImageId))
            .ToDictionary(camera => camera.ImageId);
        var errors = photos.Keys.ToDictionary(id => id, _ => new List<double>());
        var edges = new Dictionary<string, QualityConnection>(StringComparer.Ordinal);
        var neighbours = cameras.Keys.ToDictionary(id => id, _ => new HashSet<string>());
        foreach (var point in scene.Points)
        {
            if (point.Position.Length != 3 || !point.Position.All(double.IsFinite))
            {
                continue;
            }

            AddError(point, point.ImageA, point.PixelA, photos, cameras, errors);
            if (point.ImageB != point.ImageA)
            {
                AddError(point, point.ImageB, point.PixelB, photos, cameras, errors);
            }

            var linked = point.ImageA != point.ImageB && cameras.ContainsKey(point.ImageA) && cameras.ContainsKey(point.ImageB);
            if (!linked)
            {
                continue;
            }

            var a = string.CompareOrdinal(point.ImageA, point.ImageB) < 0 ? point.ImageA : point.ImageB;
            var b = a == point.ImageA ? point.ImageB : point.ImageA;
            var key = a + ":" + b;
            if (!edges.TryGetValue(key, out var edge))
            {
                edge = new QualityConnection { A = a, B = b };
                edges[key] = edge;
                neighbours[a].Add(b);
                neighbours[b].Add(a);
            }

            edge.Points++;
        }

        var allErrors = errors.Values.SelectMany(values => values).Order().ToArray();
        var result = new QualityStatistics
        {
            SparsePoints = scene.Points.Count,
            EvaluatedObservations = allErrors.Length,
            MedianReprojectionError = Percentile(allErrors, 0.5),
            P95ReprojectionError = Percentile(allErrors, 0.95),
            ConnectionCount = edges.Count,
            Connections = edges.Values.OrderByDescending(edge => edge.Points).ThenBy(edge => edge.A)
                .ThenBy(edge => edge.B).Take(10000).ToList(),
            Bundle = scene.Bundle
        };
        double[] limits = [0.25, 0.5, 1, 2, 4, 8, 16, 32];
        foreach (var error in allErrors)
        {
            var bucket = Array.FindIndex(limits, limit => error < limit);
            result.ErrorHistogram[bucket < 0 ? limits.Length : bucket]++;
        }

        var visited = new HashSet<string>();
        foreach (var id in cameras.Keys)
        {
            if (!visited.Add(id))
            {
                continue;
            }

            result.ConnectedComponents++;
            var queue = new Queue<string>();
            queue.Enqueue(id);
            while (queue.TryDequeue(out var current))
            {
                foreach (var neighbour in neighbours[current])
                {
                    if (visited.Add(neighbour))
                    {
                        queue.Enqueue(neighbour);
                    }
                }
            }
        }

        foreach (var photo in photos.Values)
        {
            var values = errors[photo.Id].Order().ToArray();
            cameras.TryGetValue(photo.Id, out var camera);
            result.Photos.Add(new QualityPhotoStatistics
            {
                Id = photo.Id,
                Name = photo.Name,
                Camera = photo.Camera,
                Width = photo.Width,
                Height = photo.Height,
                Registered = camera != null,
                Observations = values.Length,
                MedianError = Percentile(values, 0.5),
                P95Error = Percentile(values, 0.95),
                InitialFocalPixels = Positive(photo.FocalPixels),
                RefinedFocalPixels = camera == null ? null : Positive(camera.FocalPixels),
                CalibrationSource = photo.FocalSource
            });
        }

        var dates = photos.Values.Select(photo => DateTimeOffset.TryParse(photo.CapturedAt, out var date)
            ? (DateTimeOffset?)date : null).Where(date => date != null).Select(date => date!.Value).Order().ToArray();
        result.CaptureStart = dates.FirstOrDefault() == default ? null : dates[0].ToString("O");
        result.CaptureEnd = dates.Length == 0 ? null : dates[^1].ToString("O");
        return result;
    }

    private static void AddError(CloudPoint point, string id, double[] pixel, IReadOnlyDictionary<string, Photo> photos,
        IReadOnlyDictionary<string, CameraPose> cameras, Dictionary<string, List<double>> errors)
    {
        var valid = pixel.Length == 2 && pixel.All(double.IsFinite) && photos.TryGetValue(id, out _)
            && cameras.TryGetValue(id, out _);
        if (!valid)
        {
            return;
        }

        var photo = photos[id];
        if (photo.Width <= 0)
        {
            return;
        }

        var projected = CameraGeometry.ProjectPoint(photo, cameras[id], new V3(point.Position));
        if (projected.HasValue)
        {
            var dx = projected.Value.X - pixel[0];
            var dy = projected.Value.Y - pixel[1];
            var error = Math.Sqrt(dx * dx + dy * dy) * 1000 / photo.Width;
            if (double.IsFinite(error))
            {
                errors[id].Add(error);
            }
        }
    }

    private static double? Positive(double value) => double.IsFinite(value) && value > 0 ? value : null;

    private static double? Percentile(double[] values, double fraction)
    {
        if (values.Length == 0)
        {
            return null;
        }

        var index = (values.Length - 1) * fraction;
        var lower = (int)index;
        var upper = Math.Min(values.Length - 1, lower + 1);
        return values[lower] + (values[upper] - values[lower]) * (index - lower);
    }
}
