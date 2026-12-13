using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Repair;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Storage.Resources;

namespace Echo.Tests;

public sealed class VegetationCanopyTests
{
    internal void Run(TestSuite tests)
    {
        tests.Run("Canopy retries restore fixed faces without rebuilding the collision index", () =>
        {
            var mesh = new Surface
            {
                Vertices = [[0, 0, 0], [2, 0, 0], [0, 2, 0], [4, 0, 0], [6, 0, 0], [4, 2, 0]],
                Faces = [[0, 1, 2], [3, 4, 5]]
            };
            using var index = new SurfaceTriangleIndex(mesh, default);
            Span<bool> moving = stackalloc bool[] { true, false };
            var first = new SurfaceTriangle(new V3(.5, .5, -1), new V3(.5, .5, 1), new V3(1, .5, 1));
            var second = new SurfaceTriangle(new V3(4.5, .5, -1), new V3(4.5, .5, 1), new V3(5, .5, 1));
            Check(!index.Intersects(first, moving), "A moved face must not collide with its original position");
            Check(index.Intersects(second, moving), "A nearby fixed face must still block movement");
            moving[0] = false;
            Check(index.Intersects(first, moving), "A rejected move must immediately restore the original obstacle");
        });
        tests.Run("Canopy scale follows observed foliage spacing and never falls below the fusion resolution", () =>
        {
            var mesh = new Surface { Vertices = [[0, 0, 0], [2, 0, 0], [0, 2, 0]], Faces = [[0, 1, 2]] };
            Check(VegetationCanopyScale.Resolve(mesh, [true, true, true], .2, 2.5, default) == 5,
                "An already coarse canopy needs a larger approximation grid");
            Check(VegetationCanopyScale.Resolve(mesh, [false, true, true], .2, 2.5, default) == .5,
                "Rock or uncertain faces must not influence canopy spacing");
            Check(VegetationCanopyScale.Resolve(mesh, [true, true, true], 3, 2.5, default) == 7.5,
                "The scan resolution is the lower bound");
        });
        tests.Run("Canopy spacing grows when vegetation would dominate the shared triangle budget", () =>
        {
            var source = Layers();
            var labels = Enumerable.Repeat(true, source.Vertices.Count).ToArray();
            var baseline = VegetationCanopyScale.Resolve(source, labels, .01, 1, default);
            var budgeted = VegetationCanopyScale.Resolve(source, labels, .01, 1, default, 100);
            Check(budgeted > baseline * 2, "Dense foliage needs a coarser approximation under a small face budget");
            Check(VegetationCanopyScale.Resolve(source, labels, .01, 1, default, 100000) == baseline,
                "A generous budget does not increase the normal canopy tolerance");
        });
        tests.Run("Canopy consolidation merges disconnected foliage layers and reduces their surface area", () =>
        {
            var source = Layers();
            var labels = Enumerable.Repeat(true, source.Vertices.Count).ToArray();
            var result = SurfaceVegetationCanopy.Rebuild(source, labels, .5, default);
            Console.WriteLine($"  Layered canopy: {source.Faces.Count} -> {result.Surface.Faces.Count} triangles; area {Area(source):F3} -> {Area(result.Surface):F3}");
            Check(result.Surface.Faces.Count < source.Faces.Count / 4,
                $"Expected substantial consolidation, got {source.Faces.Count} -> {result.Surface.Faces.Count}, rejected {result.RejectedCells} cells");
            Check(Area(result.Surface) < Area(source) * .65, "Duplicate sheets must stop consuming two surfaces of texture");
            Check(result.MergedVertices > 0 && result.RemovedFaces > 0, "Reports consolidation separately from edge decimation");
            Check(result.Surface.SourceImages.All(string.IsNullOrEmpty), "Moved geometry needs new photograph selection");
            Check(result.VegetationVertices.Count == result.Surface.Vertices.Count && result.VegetationVertices.All(value => value),
                "Canopy material survives remapping");
            Check(source.Faces.Count == 1600 && source.SourceImages.All(value => value == "photo"), "Input artifacts are immutable");
            AssertValid(result.Surface);
        });
        tests.Run("Merging oppositely wound sheets never creates inconsistent shared edges", () =>
        {
            var source = Layers();
            var faces = source.Faces.ToArray();
            var half = faces.Length / 2;
            source.Faces.Clear();
            for (var index = 0; index < half; index++)
            {
                var opposite = faces[index + half];
                var reversed = new[] { opposite[0], opposite[2], opposite[1] };
                source.Faces.Add(index % 2 == 0 ? faces[index] : reversed);
                source.Faces.Add(index % 2 == 0 ? reversed : faces[index]);
            }

            var result = SurfaceVegetationCanopy.Rebuild(source, Enumerable.Repeat(true, source.Vertices.Count).ToArray(), .5, default);
            AssertValid(result.Surface);
        });
        tests.Run("Canopy consolidation preserves rock faces and shared material seams exactly", () =>
        {
            var source = Layers();
            source.Faces = source.Faces.Take(source.Faces.Count / 2).ToList();
            source.SourceImages = source.SourceImages.Take(source.Faces.Count).ToList();
            source.Vertices = source.Vertices.Take(source.Vertices.Count / 2).ToList();
            var labels = source.Vertices.Select(point => point[0] > .6).ToArray();
            var fixedFaces = source.Faces.Where(face => face.Any(vertex => !labels[vertex]))
                .Select(face => face.Select(vertex => new V3(source.Vertices[vertex])).ToArray()).ToArray();
            var result = SurfaceVegetationCanopy.Rebuild(source, labels, .4, default);
            Check(result.RemovedFaces > 0, "The vegetation away from rock should still consolidate");
            var triangles = result.Surface.Faces.Select(face => face.Select(vertex => new V3(result.Surface.Vertices[vertex])).ToArray()).ToArray();
            Check(fixedFaces.All(face => triangles.Any(candidate => candidate.SequenceEqual(face))), "Every protected triangle retains all three positions and winding");
            AssertValid(result.Surface);
        });
        tests.Run("Canopy keeps layered material boundaries when merging would fold the surface", () =>
        {
            var source = Layers();
            var labels = source.Vertices.Select(point => point[0] > .6).ToArray();
            var result = SurfaceVegetationCanopy.Rebuild(source, labels, .4, default);
            Check(result.RejectedCells > 0, "Unsafe joins between fixed sheets must be rejected");
            AssertValid(result.Surface);
            var fixedPoints = source.Vertices.Where((point, index) => !labels[index]).Select(point => new V3(point));
            var positions = result.Surface.Vertices.Select(point => new V3(point)).ToHashSet();
            Check(fixedPoints.All(positions.Contains), "Protected material positions survive rejected consolidation");
        });
        tests.Run("Canopy fairing flattens leaf-scale relief while retaining the underlying slope", () =>
        {
            var surface = new Surface();
            for (var y = 0; y <= 40; y++)
            {
                for (var x = 0; x <= 40; x++)
                {
                    var px = x * .4;
                    var py = y * .4;
                    surface.Vertices.Add([px, py, .15 * px + ((x + y) % 2 == 0 ? .05 : -.05)]);
                }
            }

            for (var y = 0; y < 40; y++)
            {
                for (var x = 0; x < 40; x++)
                {
                    var a = y * 41 + x;
                    surface.Faces.Add([a, a + 1, a + 42]);
                    surface.Faces.Add([a, a + 42, a + 41]);
                }
            }

            var labels = Enumerable.Repeat(true, surface.Vertices.Count).ToArray();
            var result = SurfaceVegetationCanopy.Rebuild(surface, labels, .3, default);
            var interior = result.Surface.Vertices.Where(point => point[0] > 1 && point[0] < 15
                && point[1] > 1 && point[1] < 15).ToArray();
            var error = Math.Sqrt(interior.Average(point => Math.Pow(point[2] - .15 * point[0], 2)));
            Check(error < .015, $"Canopy still follows individual leaf lumps: plane RMS {error}");
            AssertValid(result.Surface);
        });
        tests.Run("Duplicated photograph seam vertices produce the same physical canopy", () =>
        {
            var source = Layers();
            var split = new Surface();
            foreach (var face in source.Faces)
            {
                var start = split.Vertices.Count;
                foreach (var vertex in face)
                {
                    split.Vertices.Add(source.Vertices[vertex].ToArray());
                }

                split.Faces.Add([start, start + 1, start + 2]);
            }

            var expected = SurfaceVegetationCanopy.Rebuild(source, Enumerable.Repeat(true, source.Vertices.Count).ToArray(), .5, default);
            var result = SurfaceVegetationCanopy.Rebuild(split, Enumerable.Repeat(true, split.Vertices.Count).ToArray(), .5, default);
            Check(result.Surface.Faces.Count == expected.Surface.Faces.Count && Math.Abs(Area(result.Surface) - Area(expected.Surface)) < 1e-10,
                "Photograph seams must not become physical barriers or bias cell positions");
            AssertValid(result.Surface);
        });
        tests.Run("Canopy consolidation merges sheets with different triangulations without crossings", () =>
        {
            var source = Layers(alternateDiagonal: true);
            var labels = Enumerable.Repeat(true, source.Vertices.Count).ToArray();
            var result = SurfaceVegetationCanopy.Rebuild(source, labels, .5, default);
            Console.WriteLine($"  Differently triangulated canopy: {source.Faces.Count} -> {result.Surface.Faces.Count} triangles");
            Check(result.Surface.Faces.Count < source.Faces.Count / 4 && Area(result.Surface) < Area(source) * .65,
                "Both triangulations must collapse into a single canopy");
            AssertValid(result.Surface);
        });
        tests.Run("Canopy consolidation does not join separate plants at a single vertex", () =>
        {
            var surface = new Surface();
            foreach (var offset in new[] { 0d, .5 })
            {
                var start = surface.Vertices.Count;
                surface.Vertices.Add([offset, offset, 0]);
                surface.Vertices.Add([offset + .4, offset, 0]);
                surface.Vertices.Add([offset + .4, offset + .4, 0]);
                surface.Vertices.Add([offset, offset + .4, 0]);
                surface.Faces.Add([start, start + 1, start + 2]);
                surface.Faces.Add([start, start + 2, start + 3]);
            }

            var result = SurfaceVegetationCanopy.Rebuild(surface, Enumerable.Repeat(true, 8).ToArray(), .5, default);
            Check(ReferenceEquals(result.Surface, surface), "A point-contact merge must be rejected");
            Check(result.RejectedCells > 0, "The disconnected vertex fan was checked");
        });
        tests.Run("Paged canopy output survives scratch disposal and matches resident geometry", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "echo-canopy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var source = Layers();
                var labels = Enumerable.Repeat(true, source.Vertices.Count).ToArray();
                var expected = SurfaceVegetationCanopy.Rebuild(source, labels, .5, default);
                using var session = new BulkDataSession(65536 * 4, 0);
                using var work = new WorkBuffers(session, directory);
                var result = SurfaceVegetationCanopy.Rebuild(source, labels, .5, default, work);
                Check(result.Surface.Faces.Count == expected.Surface.Faces.Count && result.Surface.Vertices.Count == expected.Surface.Vertices.Count,
                    "Paging changed canopy size");
                Check(result.Surface.Vertices.Zip(expected.Surface.Vertices).All(pair => pair.First.SequenceEqual(pair.Second))
                    && result.Surface.Faces.Zip(expected.Surface.Faces).All(pair => pair.First.SequenceEqual(pair.Second)),
                    "Scratch disposal must retain the output and deterministic geometry");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
        tests.Run("Canopy approximation is bounded and independent of world coordinate magnitude", () =>
        {
            var source = Layers();
            var labels = Enumerable.Repeat(true, source.Vertices.Count).ToArray();
            var first = SurfaceVegetationCanopy.Rebuild(source, labels, .5, default);
            var shift = new V3(6300000, -4300000, 1200000);
            var moved = new Surface
            {
                Vertices = source.Vertices.Select(point => (new V3(point) + shift).Array).ToArray(),
                Faces = source.Faces
            };
            var second = SurfaceVegetationCanopy.Rebuild(moved, labels, .5, default);
            Check(first.Surface.Faces.Count == second.Surface.Faces.Count, "Translation must not change the coarse topology");
            Check(first.Surface.Vertices.Zip(second.Surface.Vertices)
                .All(pair => (new V3(pair.Second) - shift - new V3(pair.First)).Length < 1e-8), "Local coordinates retain precision");
            foreach (var point in source.Vertices)
            {
                Check(first.Surface.Vertices.Min(other => (new V3(point) - new V3(other)).Length) <= Math.Sqrt(3) * .5,
                    "Approximation stays within one cell diagonal");
            }
        });
        tests.Run("Unknown vegetation, tiny plants and cancelled canopy work preserve the original", () =>
        {
            var source = new Surface { Vertices = [[0, 0, 0], [.1, 0, 0], [0, .1, 0]], Faces = [[0, 1, 2]] };
            Check(ReferenceEquals(source, SurfaceVegetationCanopy.Rebuild(source, [false, false, false], 1, default).Surface),
                "Unknown material is untouched");
            Check(ReferenceEquals(source, SurfaceVegetationCanopy.Rebuild(source, [true, true, true], 1, default).Surface),
                "An entire plant must not disappear into a point");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try
            {
                SurfaceVegetationCanopy.Rebuild(source, [true, true, true], 1, cancelled.Token);
                throw new Exception("Expected cancellation");
            }
            catch (OperationCanceledException)
            {
            }
            Check(source.Faces.Count == 1, "Cancellation does not mutate the input");
        });
        tests.Run("Canopy classification accepts bounded depth behind leaves but never nearer occluders or rock", () =>
        {
            var fixture = new VegetationHoleRepairFixture();
            foreach (var map in fixture.Maps)
            {
                map.Depth = Enumerable.Repeat(11f, 1024).ToArray();
            }

            var strict = SurfaceVegetationClassifier.Classify(fixture.Surface, fixture.Project, fixture.Scene, fixture.Maps, fixture.Semantics, default);
            var canopy = SurfaceVegetationClassifier.Classify(fixture.Surface, fixture.Project, fixture.Scene, fixture.Maps, fixture.Semantics, default, canopyDepthTolerance: 1.1);
            Check(!strict.Any(value => value) && canopy.All(value => value), "Background stereo depths should not suppress photographed foliage");
            foreach (var map in fixture.Maps)
            {
                map.Depth = Enumerable.Repeat(8f, 1024).ToArray();
            }

            Check(!SurfaceVegetationClassifier.Classify(fixture.Surface, fixture.Project, fixture.Scene, fixture.Maps, fixture.Semantics, default,
                canopyDepthTolerance: 3).Any(value => value), "Foreground depth still occludes the canopy");
            foreach (var map in fixture.Maps)
            {
                map.Depth = Enumerable.Repeat(11f, 1024).ToArray();
                fixture.Semantics[map.ImageId].Rock = Enumerable.Repeat((byte)255, 16).ToArray();
            }

            Check(!SurfaceVegetationClassifier.Classify(fixture.Surface, fixture.Project, fixture.Scene, fixture.Maps, fixture.Semantics, default,
                canopyDepthTolerance: 1.1).Any(value => value), "Rock evidence cannot be borrowed by canopy approximation");
        });
    }

    private Surface Layers(bool alternateDiagonal = false)
    {
        var surface = new Surface();
        for (var layer = 0; layer < 2; layer++)
        {
            var start = surface.Vertices.Count;
            for (var y = 0; y <= 20; y++)
            {
                for (var x = 0; x <= 20; x++)
                {
                    surface.Vertices.Add([x * .1, y * .1, .1 + layer * .08 + .015 * Math.Sin(x) * Math.Sin(y)]);
                }
            }

            for (var y = 0; y < 20; y++)
            {
                for (var x = 0; x < 20; x++)
                {
                    var a = start + y * 21 + x;
                    var b = a + 1;
                    var c = a + 21;
                    var d = c + 1;
                    surface.Faces.Add(alternateDiagonal && layer == 1 ? [a, b, c] : [a, b, d]);
                    surface.Faces.Add(alternateDiagonal && layer == 1 ? [b, d, c] : [a, d, c]);
                    surface.SourceImages.Add("photo");
                    surface.SourceImages.Add("photo");
                }
            }
        }

        return surface;
    }

    private double Area(Surface surface) => surface.Faces.Sum(face =>
        (new V3(surface.Vertices[face[1]]) - new V3(surface.Vertices[face[0]]))
        .Cross(new V3(surface.Vertices[face[2]]) - new V3(surface.Vertices[face[0]])).Length * .5);

    private void AssertValid(Surface surface)
    {
        var edges = new Dictionary<SurfaceEdge, int>();
        var directions = new Dictionary<SurfaceEdge, bool>();
        var triangles = new List<SurfaceTriangle>();
        foreach (var face in surface.Faces)
        {
            var triangle = new SurfaceTriangle(new V3(surface.Vertices[face[0]]), new V3(surface.Vertices[face[1]]), new V3(surface.Vertices[face[2]]));
            Check((triangle.B - triangle.A).Cross(triangle.C - triangle.A).Length > 1e-12, "No degenerate triangles");
            Check(!triangles.Any(other => SurfaceTriangleIntersection.Intersects(triangle, other)), "No overlapping or crossing triangles");
            triangles.Add(triangle);
            for (var corner = 0; corner < 3; corner++)
            {
                var a = face[corner];
                var b = face[(corner + 1) % 3];
                var edge = new SurfaceEdge(Math.Min(a, b), Math.Max(a, b));
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
                Check(edges[edge] <= 2, "No non-manifold edges");
                if (!directions.TryAdd(edge, a < b))
                {
                    Check(directions[edge] != (a < b), "Adjacent triangles have consistent winding");
                }
            }
        }
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }
}
