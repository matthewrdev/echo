using Echo.Depth;
using Echo.Storage.Pages;
using Echo.Geometry;
using Echo.ImageProjection;
using Echo.Models;
using Echo.Reconstruction;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;
using Echo.Texturing.Rasterization;
using Echo.Texturing.Seams;
using SkiaSharp;

namespace Echo.Tests;

public sealed class ProcessingAllocationTests
{
    internal void Run(TestSuite tests)
    {
        tests.Run("External camera fitting retains reference poses, inliers and focal lengths", Registration);
        tests.Run("External camera refits eliminate quadratic SVD storage", RegistrationAllocation);
    }

    private void Registration()
    {
        var photo = new Photo { Id = "external", Width = 1600, Height = 1200, FocalPixels = 1200 };
        foreach (var planar in new[] { false, true })
        {
            foreach (var noise in new[] { 0d, .4 })
            {
                var matches = Matches(photo, 120, planar, noise);
                for (var index = 0; index < matches.Count; index += 5)
                {
                    matches[index] = matches[index] with
                    {
                        Pixel = [index + 20, 50]
                    };
                }

                foreach (var focal in new double?[] { 1200, null })
                {
                    var expected = ReferenceExternalCameraEstimator.Estimate(photo, matches, focal, false, default);
                    var actual = ExternalCameraEstimator.Estimate(photo, matches, focal, false, default);
                    Check((expected == null) == (actual == null), "Camera acceptance changed");
                    if (expected == null)
                    {
                        continue;
                    }

                    Compare(expected.Pose, actual!.Pose);
                    Check(expected.Inliers.SequenceEqual(actual.Inliers), "Inlier membership or order changed");
                    Check(Math.Abs(expected.MedianError - actual.MedianError) < 1e-5, "Median reprojection error changed");
                }
            }
        }

        ExpectCancelled(() => ExternalCameraEstimator.Estimate(photo, Matches(photo, 20, false, 0), 1200, true, new CancellationToken(true)));
    }

    private void RegistrationAllocation()
    {
        var photo = new Photo { Id = "external", Width = 1600, Height = 1200, FocalPixels = 1200 };
        var matches = Matches(photo, 512, false, .1);
        var workspace = new CameraNullspaceWorkspace(12);
        ExternalCameraEstimator.Fit(photo, matches, 1200, workspace);
        ReferenceExternalCameraEstimator.Fit(photo, matches, 1200);
        var start = GC.GetAllocatedBytesForCurrentThread();
        var expected = ReferenceExternalCameraEstimator.Fit(photo, matches, 1200);
        var before = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        var actual = ExternalCameraEstimator.Fit(photo, matches, 1200, workspace);
        var after = GC.GetAllocatedBytesForCurrentThread() - start;
        Compare(expected!, actual!);
        Check(after < before / 10, "Full left-singular-vector storage remains");
        Console.WriteLine($"External camera fit allocations: {before:N0} -> {after:N0} bytes.");
        matches = Matches(photo, 5000, false, 0);
        start = GC.GetAllocatedBytesForCurrentThread();
        actual = ExternalCameraEstimator.Fit(photo, matches, 1200, workspace);
        after = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(actual != null && after < 100000, "Large refit storage is not bounded");
        Check((new V3(actual!.Centre) - new V3(1, .2, -.1)).Length < 1e-6, "Large fit lost the known camera");
    }

    private List<RegistrationMatch> Matches(Photo photo, int count, bool planar, double noise)
    {
        var camera = new CameraPose { ImageId = photo.Id, Centre = [1, .2, -.1], FocalPixels = 1200 };
        var random = new Random(812);
        var matches = new List<RegistrationMatch>();
        for (var index = 0; index < count; index++)
        {
            var point = new V3(random.NextDouble() * 5 - 2, random.NextDouble() * 4 - 2,
                planar ? 12 : 8 + random.NextDouble() * 8);
            var projected = CameraGeometry.ProjectPoint(photo, camera, point)!.Value;
            matches.Add(new RegistrationMatch([projected.X + (random.NextDouble() - .5) * noise,
                projected.Y + (random.NextDouble() - .5) * noise], point));
        }

        return matches;
    }

    private void Compare(CameraPose expected, CameraPose actual)
    {
        Check((new V3(expected.Centre) - new V3(actual.Centre)).Length < 1e-5, "Camera centre changed");
        Check(expected.Rotation.Zip(actual.Rotation).All(pair => Math.Abs(pair.First - pair.Second) < 1e-5), "Camera rotation changed");
        Check(Math.Abs(expected.FocalPixels - actual.FocalPixels) < 1e-4, "Focal length changed");
    }

    private void ExpectCancelled(Action action)
    {
        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new InvalidOperationException("Cancellation was ignored");
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
