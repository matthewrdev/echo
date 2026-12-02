using Echo.Geometry;
using Echo.Models;
using Echo.Validation;

namespace Echo.Tests;

public sealed class SurfaceDepthSupportTests
{
    internal void Run(TestSuite tests)
    {
        tests.Run("Surface depth support weights area and distinguishes inferred colour from missing geometry evidence", () =>
        {
            var surface = Planes();
            var support = new SurfaceDepthSupport(surface, default, 4000);
            support.Include(View(10), default);
            var report = support.Report();
            Check(report.SampleCount == 4000 && report.SupportedSamples == 1000, "A quarter of the area, not half the faces, agrees with measured depth");
            Check(report.SupportedSurfaceFraction == .25 && report.SupportedPhotographedFraction == .25,
                "Photograph labels alone cannot certify the unsupported plane");
            Check(report.SupportedPhotographedArea == 2, "Supported photographed area uses squared model units");

            surface.SourceImages[1] = string.Empty;
            support = new SurfaceDepthSupport(surface, default, 4000);
            support.Include(View(10), default);
            report = support.Report();
            Check(report.SupportedSurfaceFraction == .25 && report.SupportedPhotographedFraction == 1,
                "Inferred colour must affect only the photographed subset");
            Check(report.SupportedPhotographedArea == 2, "Changing a label cannot create more supported area");
            surface.SourceImages[0] = string.Empty;
            support = new SurfaceDepthSupport(surface, default, 4000);
            support.Include(View(10), default);
            Check(support.Report().SupportedPhotographedFraction == 0 && support.Report().SupportedPhotographedArea == 0,
                "An untextured surface has no photographed support and must not produce NaN fractions");
        });
        tests.Run("Surface depth support is deterministic and independent of view order or duplicate views", () =>
        {
            var partial = View(10, partial: true);
            var first = new SurfaceDepthSupport(Planes(), default, 4000);
            first.Include(partial, default);
            var expected = first.Report();
            Check(expected.SupportedSamples > 100 && expected.SupportedSamples < 900, "The fixture must exercise sampled missing depth within a face");
            var repeat = new SurfaceDepthSupport(Planes(), default, 4000);
            repeat.Include(partial, default);
            Check(repeat.Report() == expected, "The same geometry and depth must choose the same barycentric samples");
            repeat.Include(partial, default);
            Check(repeat.Report() == expected, "Repeated evidence cannot count a surface sample twice");

            first.Include(View(20), default);
            var reversed = new SurfaceDepthSupport(Planes(), default, 4000);
            reversed.Include(View(20), default);
            reversed.Include(partial, default);
            Check(first.Report() == reversed.Report(), "Saved depth-map order cannot change the evidence union");
        });
        tests.Run("Missing depth, contradictory depth and cancellation cannot produce surface support", () =>
        {
            var surface = Planes();
            var support = new SurfaceDepthSupport(surface, default, 4000);
            support.Include(View(0), default);
            support.Include(View(30), default);
            Check(support.Report().SupportedSamples == 0, "Missing and distant observations must remain unsupported");
            var discontinuity = View(10);
            for (var index = 0; index < discontinuity.Map.Depth.Length; index++)
            {
                var parity = index % discontinuity.Map.Width + index / discontinuity.Map.Width;
                discontinuity.Map.Depth[index] = parity % 2 == 0 ? 5 : 15;
            }

            support.Include(discontinuity, default);
            Check(support.Report().SupportedSamples == 0, "A foreground/background mean cannot manufacture plane support");
            support.Include(View(10), default);
            support.Include(View(20), default);
            Check(support.Report().SupportedSurfaceFraction == 1, "Two agreeing views cover both known planes");

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Expect<OperationCanceledException>(() => support.Include(View(10), cancellation.Token));
            Expect<OperationCanceledException>(() => new SurfaceDepthSupport(surface, cancellation.Token));
            Expect<ArgumentOutOfRangeException>(() => new SurfaceDepthSupport(surface, default, 20001));
            Expect<InvalidDataException>(() => new SurfaceDepthSupport(new Surface(), default));
        });
    }

    private Surface Planes() => new()
    {
        Vertices = [[-1, -1, 10], [1, -1, 10], [-1, 1, 10], [-1, -1, 20], [2, -1, 20], [-1, 3, 20]],
        Faces = [[0, 1, 2], [3, 4, 5]],
        SourceImages = ["photograph", "photograph"]
    };

    private DepthView View(float depth, bool partial = false)
    {
        var photo = new Photo { Id = "photograph", Width = 640, Height = 640, FocalPixels = 512 };
        var map = new DepthMap { ImageId = photo.Id, Width = 64, Height = 64, Depth = new float[64 * 64] };
        for (var index = 0; index < map.Depth.Length; index++)
        {
            map.Depth[index] = partial && index % map.Width < map.Width / 2 ? 0 : depth;
        }

        return new DepthView(photo, new CameraPose { ImageId = photo.Id }, map);
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private void Expect<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }
}
