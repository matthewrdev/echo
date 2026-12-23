using Echo.Geometry;
using Echo.Models;
using Echo.Texturing.Layout;

namespace Echo.Texturing.Adaptive;

internal static class ChartDetail
{
    public static double[] Measure(ChartSurface surface, IList<string> sources, bool[] inferred,
        ProjectData project, ReconstructionScene scene, CancellationToken cancellation)
    {
        var photos = project.Images.ToDictionary(photo => photo.Id);
        var cameras = new Dictionary<string, ChartCamera>();
        foreach (var camera in scene.Cameras)
        {
            if (!photos.TryGetValue(camera.ImageId, out var photo))
            {
                continue;
            }

            var valid = camera.FocalPixels > 0 && photo.Width > 0 && photo.Height > 0;
            if (valid)
            {
                cameras[camera.ImageId] = new ChartCamera(camera, photo);
            }
        }

        var weights = Enumerable.Repeat(1d, surface.Count).ToArray();
        var density = new double[surface.Count];
        var photographed = new List<int>();
        for (var face = 0; face < surface.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!inferred[face] && cameras.TryGetValue(sources[face], out var camera))
            {
                density[face] = camera.Density(surface.Centres[face], surface.Normals[face]);
                photographed.Add(face);
            }
        }

        if (photographed.Count == 0)
        {
            return weights;
        }

        var support = new double[surface.Count];
        var depth = new float[cameras.Values.Max(camera => checked(camera.Width * camera.Height))];
        var projections = new V3[surface.Count];
        var subject = project.Settings.MeshBoundaryTrim.UsesSubjectField();
        foreach (var camera in cameras.Values)
        {
            camera.Accumulate(surface, inferred, support, depth, projections, cancellation, subject);
        }

        if (subject)
        {
            // Projected pixel count is an area. Convert it to a linear
            // sampling rate before allocating a chart's linear scale. A
            // robust upper bound prevents close-ups monopolising the atlas.
            var ordered = photographed.OrderBy(face => support[face]).ToArray();
            var total = ordered.Sum(face => surface.Areas[face]);
            var upper = Percentile(ordered, support, surface.Areas, total * .87);
            if (upper > 0)
            {
                foreach (var face in photographed)
                {
                    var rate = Math.Sqrt(Math.Min(1, support[face] / upper));
                    weights[face] = .7 + 2.3 * rate;
                }
            }
            return weights;
        }

        foreach (var face in photographed)
        {
            support[face] *= density[face] * density[face];
        }

        // Reward both native photographic resolution and corroboration by
        // multiple centred views. Weight percentiles by area, not tessellation.
        AddRamp(weights, photographed, surface.Areas, density, .55, .90);
        AddRamp(weights, photographed, surface.Areas, support, .68, .85);
        return weights;
    }

    private static void AddRamp(double[] weights, List<int> faces, double[] areas, double[] values, double low, double high)
    {
        var ordered = faces.OrderBy(face => values[face]).ToArray();
        var total = ordered.Sum(face => areas[face]);
        var lower = Percentile(ordered, values, areas, low * total);
        var upper = Percentile(ordered, values, areas, high * total);
        if (!(upper > lower))
        {
            return;
        }

        foreach (var face in ordered)
        {
            var t = Math.Clamp((values[face] - lower) / (upper - lower), 0, 1);
            weights[face] += t * t * (3 - 2 * t);
        }
    }

    private static double Percentile(int[] ordered, double[] values, double[] areas, double target)
    {
        var previous = values[ordered[0]];
        var sum = 0d;
        foreach (var face in ordered)
        {
            var area = areas[face];
            if (area > 0 && sum + area >= target)
            {
                return previous + (values[face] - previous) * ((target - sum) / area);
            }

            previous = values[face];
            sum += area;
        }

        return previous;
    }

    public static void Assign(List<TexturePatch> patches, double[] weights, IList<double> areas, int[] groups)
    {
        foreach (var patch in patches)
        {
            var area = 0d;
            var weighted = 0d;
            foreach (var face in patch.Faces)
            {
                area += areas[face];
                weighted += areas[face] * weights[face];
            }

            var scale = area > 0 ? weighted / area : 1;
            var detailed = area > 0 && groups[patch.Faces[0]] == ChartAllocation.DetailedGroup;
            patch.DetailScale = detailed ? Math.Max(ChartAllocation.DetailFloor, scale) : scale;
        }
    }
}
