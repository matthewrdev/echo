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
        tests.Run("Seam tiles and indexed bands preserve every output byte", Seams);
        tests.Run("Sparse seam snapshots avoid full atlas copies", SeamAllocation);
        tests.Run("Seam band events preserve strip order with bounded index storage", SeamBands);
        tests.Run("Chart workspaces retain accepted and rejected reference joins", Charts);
        tests.Run("Depth selection preserves exact sorted statistics and source samples", DepthStatistics);
        tests.Run("Four-reference selection retains stable ties and visibility scores", FlareSelection);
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

    private void Seams()
    {
        var random = new Random(183);
        var mesh = SeamMesh();
        foreach (var size in new[] { 32, 64, 256, 1024 })
        {
            var pixels = Enumerable.Range(0, size * size).Select(_ =>
                new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256),
                    (byte)(random.Next(8) == 0 ? 0 : 255))).ToArray();
            foreach (var width in new[] { 0, 1, 4, 16 })
            {
                for (var attempt = 0; attempt < 12; attempt++)
                {
                    // Different orientations, long diagonals, borders and distant islands.
                    var uvs = Enumerable.Range(0, 6).Select(_ => new[] { random.NextDouble(), random.NextDouble() }).ToArray();
                    var expected = (SKColor[])pixels.Clone();
                    var actual = (SKColor[])pixels.Clone();
                    ReferenceTextureSeamSoftener.Apply(expected, size, mesh, uvs, width, default);
                    TextureSeamSoftener.Apply(actual, size, mesh, uvs, width, default);
                    Check(expected.AsSpan().SequenceEqual(actual), $"Seam bytes changed at {size}px, width {width}, sample {attempt}");
                }
            }
        }
    }

    private void SeamAllocation()
    {
        const int size = 2048;
        var pixels = Enumerable.Repeat(new SKColor(100, 80, 60), size * size).ToArray();
        var first = new TextureSeamTriangle(new V3(20, 20, 0), new V3(100, 80, 0), new V3(20, 100, 0));
        var second = new TextureSeamTriangle(new V3(1500, 1500, 0), new V3(1600, 1600, 0), new V3(1500, 1600, 0));
        var snapshot = new TextureSeamSnapshot(pixels, size, [new TextureSeamPair(first, second)], 16, default);
        Check(snapshot.CopiedPixelCount < pixels.Length / 20, "Sparse seams still copy the full atlas");
        Console.WriteLine($"Sparse seam snapshot: {pixels.Length * 4:N0} -> {snapshot.CopiedPixelCount * 4:N0} pixel bytes.");
        ExpectCancelled(() => new TextureSeamSnapshot(pixels, size, [new TextureSeamPair(first, second)], 16, new CancellationToken(true)));
    }

    private void SeamBands()
    {
        var random = new Random(123);
        var seams = new List<TextureSeamPair>();
        for (var index = 0; index < 1000; index++)
        {
            var first = new TextureSeamTriangle(new V3(0, random.Next(-32, 8192), 0),
                new V3(4000, random.Next(8192), 0), new V3(0, 8192, 0));
            var second = first with
            {
                MaximumBlendWidth = index % 5 == 0 ? 0 : 4
            };
            seams.Add(new TextureSeamPair(first, second));
        }

        var start = GC.GetAllocatedBytesForCurrentThread();
        var bands = new TextureSeamBands(seams, 8192, 32, 4);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(allocated < 200000, "Band indexing duplicates long seams into every band");
        for (var band = 0; band < 256; band++)
        {
            var expected = new List<int>();
            for (var strip = 0; strip < seams.Count * 2; strip++)
            {
                var seam = seams[strip / 2];
                var triangle = strip % 2 == 0 ? seam.First : seam.Second;
                var width = Math.Min(4, triangle.MaximumBlendWidth);
                var intersects = Math.Max(triangle.A.Y, triangle.B.Y) + width >= band * 32
                    && Math.Min(triangle.A.Y, triangle.B.Y) - width < (band + 1) * 32;
                if (width >= .25 && intersects)
                {
                    expected.Add(strip);
                }
            }

            Check(expected.SequenceEqual(bands.Advance(band)), "Active seam order or band membership changed");
        }
    }

    private Surface SeamMesh() => new Surface
    {
        Vertices = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [1, 0, 0], [1, 1, 0], [0, 1, 0]],
        Faces = [[0, 1, 2], [3, 4, 5]],
        SourceImages = ["a", "b"]
    };

    private void Charts()
    {
        var workspace = new TextureChartMergeWorkspace();
        foreach (var rows in new[] { 1, 5, 16, 1 })
        {
            var mesh = new Surface();
            for (var y = 0; y <= rows; y++)
            {
                for (var x = 0; x <= rows * 2; x++)
                {
                    mesh.Vertices.Add([(double)x, (double)y, 0]);
                }
            }

            TexturePatch[] patches = [new TexturePatch(), new TexturePatch()];
            for (var y = 0; y < rows; y++)
            {
                for (var x = 0; x < rows * 2; x++)
                {
                    var vertex = y * (rows * 2 + 1) + x;
                    var patch = patches[x < rows ? 0 : 1];
                    Add([vertex, vertex + 1, vertex + rows * 2 + 1], patch);
                    Add([vertex + 1, vertex + rows * 2 + 2, vertex + rows * 2 + 1], patch);
                }
            }

            void Add(int[] triangle, TexturePatch patch)
            {
                patch.Faces.Add(mesh.Faces.Count);
                mesh.Faces.Add(triangle);
                patch.Triangles.Add(triangle);
                foreach (var vertex in triangle)
                {
                    var point = mesh.Vertices[vertex];
                    patch.Coordinates.TryAdd(vertex, [point[0], point[1]]);
                }
            }

            var geometry = new TextureChartGeometry(mesh, default);
            foreach (var scale in new[] { 1d, 2, 10 })
            {
                var first = patches[0];
                var second = patches[1];
                foreach (var entry in second.Coordinates)
                {
                    var point = mesh.Vertices[entry.Key];
                    entry.Value[0] = point[0] * scale + 3;
                    entry.Value[1] = point[1] * scale + 3;
                }

                var expected = ReferenceTextureChartStitcher.Join(geometry, first, second, default, false, null, "test");
                for (var repeat = 0; repeat < 3; repeat++)
                {
                    var actual = TextureChartStitcher.Join(geometry, first, second, default, false, null, "test", workspace);
                    Check((expected == null) == (actual == null), "Chart acceptance changed");
                    if (expected != null)
                    {
                        Check(expected.Faces.SequenceEqual(actual!.Faces), "Chart face order changed");
                        Check(expected.Triangles.SelectMany(triangle => triangle).SequenceEqual(actual.Triangles.SelectMany(triangle => triangle)), "Chart topology changed");
                        Check(expected.Coordinates.SelectMany(entry => entry.Value).SequenceEqual(actual.Coordinates.SelectMany(entry => entry.Value)), "Chart coordinates changed");
                    }
                }

                if (rows == 16 && scale == 1)
                {
                    var start = GC.GetAllocatedBytesForCurrentThread();
                    ReferenceTextureChartStitcher.Join(geometry, first, second, default, false, null, "test");
                    var before = GC.GetAllocatedBytesForCurrentThread() - start;
                    start = GC.GetAllocatedBytesForCurrentThread();
                    TextureChartStitcher.Join(geometry, first, second, default, false, null, "test", workspace);
                    var after = GC.GetAllocatedBytesForCurrentThread() - start;
                    Check(after < before, "Chart candidate reuse did not reduce allocations");
                    Console.WriteLine($"Chart candidate allocations: {before:N0} -> {after:N0} bytes for {mesh.Faces.Count:N0} triangles.");
                }
            }

            workspace.Release(patches[0], patches[1]);
        }
    }

    private void DepthStatistics()
    {
        var random = new Random(42);
        foreach (var count in new[] { 0, 1, 2, 3, 100, 10001 })
        {
            foreach (var shape in new[] { 0, 1, 2, 3 })
            {
                var values = Enumerable.Range(0, count).Select(index => shape switch
                {
                    0 => (float)random.NextDouble() * 100,
                    1 => (float)index,
                    2 => (float)(count - index),
                    _ => 5f
                }).ToArray();
                if (count > 20)
                {
                    values[0] = float.NaN;
                    values[1] = float.PositiveInfinity;
                    values[2] = -1;
                    values[3] = 0;
                }

                var original = (float[])values.Clone();
                var sorted = values.Where(value => float.IsFinite(value) && value > 0).Order().ToArray();
                var actual = AcceptedDepthRange.Measure(values, default);
                Check(values.AsSpan().SequenceEqual(original), "Statistics modified the source map");
                if (sorted.Length == 0)
                {
                    Check(actual == null, "Empty range changed");
                }
                else
                {
                    Check(actual != null && actual.Near == sorted[0] && actual.Far == sorted[^1]
                        && actual.Median == sorted[sorted.Length / 2] && actual.SampleCount == sorted.Length, "Depth statistics differ from sorting");
                }
            }
        }

        foreach (var paged in new[] { false, true })
        {
            var values = new[] { 0f, float.NaN, 2f, 3f };
            var confidence = new[] { .1f, .2f, .3f, .4f };
            var map = new DepthMap { Depth = values, Confidence = confidence };
            if (paged)
            {
                map.Samples = new PagedDepthSamples(values, confidence);
            }

            var output = new float[2];
            map.ReadDepth(1, output);
            Check(output.AsSpan().SequenceEqual(values.AsSpan(1, 2)), "Bulk depth read changed samples");
            map.ReadConfidence(1, output);
            Check(output.AsSpan().SequenceEqual(confidence.AsSpan(1, 2)), "Bulk confidence read changed samples");
            map.Confidence = [];
            map.Samples = paged ? new PagedDepthSamples(values, Array.Empty<float>()) : null;
            map.ReadConfidence(1, output);
            Check(output.All(value => value == 0), "Absent confidence did not clear the destination");
        }

        ExpectCancelled(() => AcceptedDepthRange.Measure(new float[100], new CancellationToken(true)));
    }

    private void FlareSelection()
    {
        var source = new RestorationPhoto(new Photo { Id = "source", Width = 1600, Height = 1200, FocalPixels = 1200 }, new CameraPose());
        var photos = Enumerable.Range(0, 50).Select(index => new RestorationPhoto(
            new Photo { Id = index.ToString(), Width = 1600, Height = 1200, FocalPixels = index % 4 == 0 ? 600 : 1200 },
            new CameraPose { Centre = [index % 5 * .1, 0, 0] })).Append(source).ToArray();
        var references = new RestorationPhoto[4];
        var scores = new double[4];
        foreach (var point in new[] { new V3(0, 0, 10), new V3(50, 0, 10), new V3(0, 0, -10) })
        {
            var normal = new V3(0, 0, 1);
            var score = source.Score(point, normal);
            var expected = photos.Where(photo => photo.Photo.Id != source.Photo.Id)
                .Where(photo => photo.Score(point, normal) >= score * .5)
                .OrderByDescending(photo => photo.Score(point, normal)).Take(4).ToArray();
            var count = LensFlareReferenceSelector.Select(photos, source, point, normal, score, references, scores);
            Check(expected.SequenceEqual(references.Take(count)), "Stable top-four selection changed");
        }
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
