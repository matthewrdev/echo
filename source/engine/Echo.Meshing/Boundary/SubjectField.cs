using Echo.Geometry;
using Echo.Meshing.Visibility;

namespace Echo.Meshing.Boundary;

// Each camera votes once around the median depth of its central rays. A
// bounded lattice lets a long traverse describe a curved or broken subject.
internal sealed class SubjectField
{
    private readonly V3 origin;
    private readonly double spacing;
    private readonly int width;
    private readonly int height;
    private readonly int depth;
    private readonly float[] scores;

    internal SubjectField(List<SubjectFootprint> samples, MeshDepthContext context, CancellationToken cancellation, bool guide)
    {
        var span = samples.OrderBy(s => s.Width).ElementAt(samples.Count / 2).Width;
        var density = samples.OrderBy(s => s.Density).ElementAt(samples.Count / 2).Density;
        var margin = new V3(1, 1, 1) * (guide ? 3 * span : 2 * span);
        origin = new V3(samples.Min(s => s.Centre.X), samples.Min(s => s.Centre.Y), samples.Min(s => s.Centre.Z)) - margin;
        var extent = new V3(samples.Max(s => s.Centre.X), samples.Max(s => s.Centre.Y), samples.Max(s => s.Centre.Z)) + margin - origin;
        spacing = Math.Max(span / 10, extent.Length / 180);
        width = 2 + (int)(extent.X / spacing);
        height = 2 + (int)(extent.Y / spacing);
        depth = 2 + (int)(extent.Z / spacing);
        scores = new float[checked(width * height * depth)];
        var rays = new V3[scores.Length];
        var best = new float[scores.Length];
        for (var i = 0; i < samples.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sample = samples[i];
            var p = (sample.Centre - origin) / spacing;
            var radius = Math.Clamp(sample.Width, span * .65, span * 1.4) / spacing;
            var confidence = Math.Clamp(sample.Density / density, .4, 1.4) * Math.Sqrt(sample.Incidence);
            for (var z = Math.Max(0, (int)(p.Z - radius)); z <= Math.Min(depth - 1, p.Z + radius); z++)
            {
                for (var y = Math.Max(0, (int)(p.Y - radius)); y <= Math.Min(height - 1, p.Y + radius); y++)
                {
                    for (var x = Math.Max(0, (int)(p.X - radius)); x <= Math.Min(width - 1, p.X + radius); x++)
                    {
                        var d = new V3(x, y, z) - p;
                        var kernel = 1 - d.Dot(d) / (radius * radius);
                        if (kernel <= 0)
                        {
                            continue;
                        }

                        var index = x + width * (y + height * z);
                        var value = (float)(confidence * kernel * kernel);
                        rays[index] += sample.Direction * value;
                        scores[index] += value;
                        best[index] = Math.Max(value, best[index]);
                    }
                }
            }
        }

        // Weighted directional variance rewards converging views. Subtract
        // the strongest vote so one photograph alone cannot grow the crop.
        for (var i = 0; i < scores.Length; i++)
        {
            if (scores[i] > 0)
            {
                var convergence = Math.Clamp(80 * (1 - rays[i].Length / scores[i]), 0, 1);
                scores[i] = (float)((scores[i] - best[i]) * (.65 + .35 * convergence));
            }
        }

        Extend(context.Views, span, cancellation);
        if (guide)
        {
            // Preserve roughly one short camera footprint around the face
            // for approach terrain, the cliff rim and other landmarks.
            SubjectContext.Expand(scores, width, height, depth, span / spacing, cancellation);
        }
    }

    private void Extend(DepthView[] views, double span, CancellationToken cancellation)
    {
        // Count distinct cameras, regardless of sample density within a
        // photograph. The field remains bounded by the camera traverse.
        var support = new byte[scores.Length];
        var last = new int[scores.Length];
        var radius = Math.Max(1.5, .32 * span / spacing);
        for (var camera = 0; camera < views.Length; camera++)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var point in SubjectObservations.Sample(views[camera], span))
            {
                var p = (point - origin) / spacing;
                for (var z = Math.Max(0, (int)(p.Z - radius)); z <= Math.Min(depth - 1, p.Z + radius); z++)
                {
                    for (var y = Math.Max(0, (int)(p.Y - radius)); y <= Math.Min(height - 1, p.Y + radius); y++)
                    {
                        for (var x = Math.Max(0, (int)(p.X - radius)); x <= Math.Min(width - 1, p.X + radius); x++)
                        {
                            var index = x + width * (y + height * z);
                            var delta = new V3(x, y, z) - p;
                            var close = delta.Dot(delta) <= radius * radius;
                            var needsVote = last[index] != camera + 1 && support[index] < 6;
                            if (close && needsVote)
                            {
                                last[index] = camera + 1;
                                support[index]++;
                            }
                        }
                    }
                }
            }
        }

        for (var i = 0; i < support.Length; i++)
        {
            if (support[i] >= 3)
            {
                scores[i] = Math.Max(scores[i], .16f * support[i]);
            }
        }
    }

    public bool Contains(V3 point)
    {
        var p = (point - origin) / spacing;
        var inside = p.X >= 0 && p.Y >= 0 && p.Z >= 0;
        var bounded = p.X < width - 1 && p.Y < height - 1 && p.Z < depth - 1;
        if (!inside || !bounded)
        {
            return false;
        }

        var x = (int)p.X;
        var y = (int)p.Y;
        var z = (int)p.Z;
        var index = x + width * (y + height * z);
        var dz = p.Z - z;
        return Plane(index, p.X - x, p.Y - y) * (1 - dz) + Plane(index + width * height, p.X - x, p.Y - y) * dz >= .32;
    }

    private double Plane(int i, double x, double y) =>
        (scores[i] * (1 - x) + scores[i + 1] * x) * (1 - y)
        + (scores[i + width] * (1 - x) + scores[i + width + 1] * x) * y;
}
