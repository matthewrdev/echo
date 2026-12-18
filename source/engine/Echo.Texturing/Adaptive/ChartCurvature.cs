using Echo.Geometry;

namespace Echo.Texturing.Adaptive;

internal sealed class ChartCurvature
{
    public ChartCurvature(ChartSurface surface, CancellationToken cancellation)
    {
        Normals = Smooth(surface, cancellation);
        var curvature = Measure(surface, Normals, cancellation);
        Mass = new double[surface.Count];
        Distance = new double[surface.Neighbours.Length];
        Strength = new double[Distance.Length];
        for (var face = 0; face < surface.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            Mass[face] = (.55 + Math.Sqrt(surface.Areas[face])) * (.35 + 5 * curvature[face]);
            for (var edge = 3 * face; edge < 3 * face + 3; edge++)
            {
                var other = surface.Neighbours[edge];
                if (other < 0)
                {
                    continue;
                }

                // Creases slow geodesic growth and make cheaper seams. Keep
                // the unsmoothed signal weak so scan noise cannot dominate.
                var bend = 1 - Math.Clamp(Normals[face].Dot(Normals[other]), -1, 1);
                var raw = 1 - Math.Clamp(surface.Normals[face].Dot(surface.Normals[other]), -1, 1);
                var distance = (surface.Centres[face] - surface.Centres[other]).Length;
                Distance[edge] = (.75 + distance) * (1 + 25 * bend + .8 * raw + 3 * (curvature[face] + curvature[other]));
                Strength[edge] = Math.Max(1, Math.Round(1000 * surface.Lengths[edge] / (1 + 12 * bend + .8 * raw)));
            }
        }
    }

    public V3[] Normals
    {
        get;
    }
    public double[] Mass
    {
        get;
    }
    public double[] Distance
    {
        get;
    }
    public double[] Strength
    {
        get;
    }

    private V3[] Smooth(ChartSurface surface, CancellationToken cancellation)
    {
        var current = (V3[])surface.Normals.Clone();
        var next = new V3[current.Length];
        for (var step = 0; step < 6; step++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var face = 0; face < current.Length; face++)
            {
                var sum = current[face] * 3;
                for (var edge = face * 3; edge < face * 3 + 3; edge++)
                {
                    var other = surface.Neighbours[edge];
                    if (other >= 0)
                    {
                        sum += current[other];
                    }
                }

                next[face] = sum.Unit;
            }

            (current, next) = (next, current);
        }

        return current;
    }

    private double[] Measure(ChartSurface surface, V3[] normals, CancellationToken cancellation)
    {
        var current = Array.ConvertAll(normals, normal => new NormalMoments(normal));
        var next = new NormalMoments[current.Length];
        for (var step = 0; step < 10; step++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var face = 0; face < current.Length; face++)
            {
                var sum = current[face];
                var count = 1;
                for (var edge = face * 3; edge < face * 3 + 3; edge++)
                {
                    var other = surface.Neighbours[edge];
                    if (other >= 0)
                    {
                        sum += current[other];
                        count++;
                    }
                }

                next[face] = sum / count;
            }

            (current, next) = (next, current);
        }

        return Array.ConvertAll(current, moment => moment.Deviation());
    }
}
