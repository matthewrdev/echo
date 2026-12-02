using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;

namespace Echo.Validation;

/// <summary>
/// A bounded, deterministic surface sample accumulated across saved depth views.
/// Measures consistency with reconstructed depth evidence, not ground-truth accuracy.
/// </summary>
public sealed class SurfaceDepthSupport
{
    private readonly SurfaceDepthSample[] samples;
    private readonly bool[] supported;
    private readonly double area;

    public SurfaceDepthSupport(Surface surface, CancellationToken cancellation, int sampleCount = 10000)
    {
        cancellation.ThrowIfCancellationRequested();
        if (sampleCount < 1 || sampleCount > 20000)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleCount));
        }

        if (surface.Faces.Count == 0 || surface.SourceImages.Count != surface.Faces.Count)
        {
            throw new InvalidDataException("Depth support requires a surface with photographic assignments.");
        }

        var reader = new SurfaceGeometryReader(surface);
        var cumulative = new double[surface.Faces.Count];
        for (var index = 0; index < cumulative.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var triangle = reader.Face(index);
            var a = reader.Vertex(triangle.A);
            var b = reader.Vertex(triangle.B);
            var c = reader.Vertex(triangle.C);
            area += (b - a).Cross(c - a).Length * .5;
            cumulative[index] = area;
        }

        if (!(area > 0) || !double.IsFinite(area))
        {
            throw new InvalidDataException("Depth support requires a finite, positive surface area.");
        }

        samples = new SurfaceDepthSample[sampleCount];
        supported = new bool[sampleCount];
        var random = new Random(672);
        var face = 0;
        for (var index = 0; index < sampleCount; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var target = (index + .5) * area / sampleCount;
            while (cumulative[face] < target)
            {
                face++;
            }

            var triangle = reader.Face(face);
            var a = reader.Vertex(triangle.A);
            var b = reader.Vertex(triangle.B);
            var c = reader.Vertex(triangle.C);
            // Equal-area strata avoid weighting small triangles as heavily as
            // large ones; square-root barycentrics sample each chosen face uniformly.
            var u = Math.Sqrt(random.NextDouble());
            var v = random.NextDouble();
            var point = a * (1 - u) + b * (u * (1 - v)) + c * (u * v);
            samples[index] = new SurfaceDepthSample(point, !string.IsNullOrEmpty(surface.SourceImages[face]));
        }
    }

    public void Include(DepthView view, CancellationToken cancellation)
    {
        for (var index = 0; index < samples.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (supported[index])
            {
                continue;
            }

            var observation = view.Observe(samples[index].Position, .025);
            if (!observation.IsValid)
            {
                continue;
            }

            // Observe rejects mixed foreground/background depth interpolation.
            // Missing or occluded depth is not support. One agreeing view suffices;
            // this is deliberately separate from multi-view reconstruction accuracy.
            var tolerance = Math.Max(observation.CameraDepth * .025, observation.CameraDepth / view.Focal * 3);
            supported[index] = Math.Abs(observation.Distance) <= tolerance;
        }
    }

    public SurfaceDepthSupportReport Report()
    {
        var photographed = 0;
        var supportedSamples = 0;
        var supportedPhotographed = 0;
        for (var index = 0; index < samples.Length; index++)
        {
            if (samples[index].Photographed)
            {
                photographed++;
                if (supported[index])
                {
                    supportedPhotographed++;
                }
            }

            if (supported[index])
            {
                supportedSamples++;
            }
        }

        return new SurfaceDepthSupportReport(samples.Length, photographed, supportedSamples, supportedPhotographed, area);
    }
}
