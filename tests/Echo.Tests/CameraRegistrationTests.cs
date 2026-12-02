using Echo.Geometry;
using Echo.Models;
using Echo.Reconstruction;

namespace Echo.Tests;

public sealed class CameraRegistrationTests
{
    internal void Run(TestSuite tests)
    {
        tests.Run("Registration retains reference poses with planar, spatial, noisy and outlier observations", Equivalence);
        tests.Run("Registration index preserves rounded keys, first observations and concurrent readers", Index);
        tests.Run("Camera refits use bounded storage and remove quadratic SVD allocation", Allocations);
    }

    private void Equivalence()
    {
        foreach (var planar in new[] { false, true })
        {
            foreach (var noise in new[] { 0.0, .4 })
            {
                var fixture = Create(160, planar, noise);
                var pair = fixture.Pairs[0];
                for (var index = 0; index < pair.Matches.Count; index += 5)
                {
                    pair.Matches[index].B = [100 + index, 200];
                }

                var expected = ReferenceCameraRegistrar.Register(fixture.Photo, fixture.Pairs, fixture.Points, new Random(93));
                var indexLookup = new CameraRegistrationIndex(fixture.Pairs, fixture.Points, default);
                var actual = CameraRegistrar.Register(fixture.Photo, indexLookup, new Random(93), default);
                Compare(expected, actual, 1e-6);
                Check((new V3(actual!.Centre) - new V3(fixture.Truth.Centre)).Length < .05, "Known camera position regressed");
            }
        }
    }

    private void Index()
    {
        var fixture = Create(80, false, 0);
        var pixels = new[] { .05, -.05, .15, .25, .35, 1.15, -.01, 0.0, -0.0, double.NaN, double.PositiveInfinity };
        for (var index = 0; index < pixels.Length; index++)
        {
            var pixel = new[] { pixels[index], 2.0 };
            fixture.Points.Add(new CloudPoint { ImageA = "reference", PixelA = pixel, ImageB = "other", PixelB = pixel, Position = [index, 1, 10] });
            fixture.Pairs[0].Matches.Add(new Match { A = pixel, B = [index + .1, 3] });
        }

        fixture.Points.Add(fixture.Points[0]);
        fixture.Pairs.Add(fixture.Pairs[0]);
        var expected = ReferenceCameraRegistrar.CollectObservations(fixture.Photo.Id, fixture.Pairs, fixture.Points, default);
        var lookup = new CameraRegistrationIndex(fixture.Pairs, fixture.Points, default);
        Parallel.For(0, 8, _ =>
        {
            var actual = lookup.Collect(fixture.Photo.Id, default);
            Check(expected.Count == actual.Count, "Observation deduplication changed");
            for (var index = 0; index < expected.Count; index++)
            {
                Check(ReferenceEquals(expected[index].Point, actual[index].Point)
                    && ReferenceEquals(expected[index].Pixel, actual[index].Pixel), "First-wins ordering or coordinate rounding changed");
            }
        });

        var cancelled = false;
        try
        {
            lookup.Collect(fixture.Photo.Id, new CancellationToken(true));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        Check(cancelled, "Reusing the index must still honor cancellation");
    }

    private void Allocations()
    {
        var fixture = Create(512, false, .1);
        var workspace = new CameraNullspaceWorkspace(12);
        CameraRegistrar.FitPose(fixture.Photo, fixture.Observations, workspace);
        ReferenceCameraRegistrar.FitPose(fixture.Photo, fixture.Observations);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var expected = ReferenceCameraRegistrar.FitPose(fixture.Photo, fixture.Observations);
        var referenceBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        var actual = CameraRegistrar.FitPose(fixture.Photo, fixture.Observations, workspace);
        var actualBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Compare(expected, actual, 1e-6);
        Console.WriteLine($"Camera refit allocated {referenceBytes:N0} -> {actualBytes:N0} bytes for 512 observations.");
        Check(actualBytes < referenceBytes / 10, "Refit must eliminate the unused quadratic left-vector allocation");

        foreach (var planar in new[] { false, true })
        {
            var large = Create(5000, planar, 0);
            before = GC.GetAllocatedBytesForCurrentThread();
            var pose = planar ? PlanarPoseEstimator.Fit(large.Photo, large.Observations)
                : CameraRegistrar.FitPose(large.Photo, large.Observations, workspace);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Compare(large.Truth, pose, 1e-6);
            Check(allocated < 1024 * 1024, "Large camera fits must use bounded scratch storage");
        }
    }

    private CameraRegistrationFixture Create(int count, bool planar, double noise)
    {
        var fixture = new CameraRegistrationFixture
        {
            Photo = new Photo { Id = "candidate", Width = 1600, Height = 1200, FocalPixels = 1200 },
            Truth = new CameraPose { ImageId = "candidate", Centre = [1, .2, -.1] }
        };
        var pair = new ImagePair { A = "reference", B = "candidate" };
        fixture.Pairs.Add(pair);
        var random = new Random(812);
        for (var index = 0; index < count; index++)
        {
            var point = new V3(random.NextDouble() * 5 - 2, random.NextDouble() * 4 - 2, planar ? 12 : 8 + random.NextDouble() * 8);
            var projected = CameraGeometry.ProjectPoint(fixture.Photo, fixture.Truth, point)!.Value;
            double[] own = [projected.X + (random.NextDouble() - .5) * noise, projected.Y + (random.NextDouble() - .5) * noise];
            double[] other = [index, index + 1];
            var position = point.Array;
            fixture.Observations.Add(new Observation { Pixel = own, Point = position });
            fixture.Points.Add(new CloudPoint { ImageA = "reference", PixelA = other, ImageB = "other", PixelB = other, Position = position });
            pair.Matches.Add(new Match { A = other, B = own });
        }

        return fixture;
    }

    private void Compare(CameraPose? expected, CameraPose? actual, double tolerance)
    {
        Check(expected != null && actual != null, "Registration unexpectedly rejected a supported camera");
        Check((new V3(expected!.Centre) - new V3(actual!.Centre)).Length < tolerance, "Camera centre differs from the reference");
        for (var index = 0; index < 9; index++)
        {
            Check(Math.Abs(expected.Rotation[index] - actual.Rotation[index]) < tolerance, "Camera rotation differs from the reference");
        }
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
