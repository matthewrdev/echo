using Echo.Geometry;
using Echo.Meshing;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Simplification;
using Echo.Storage.Artifacts;
using Echo.Storage.Resources;

namespace Echo.Tests;

public sealed class MeshCollisionTests
{
    private readonly IEdgeCollapse simplifier;
    private readonly ISurfaceDetailRefitter refitter;

    public MeshCollisionTests(IEdgeCollapse simplifier, ISurfaceDetailRefitter refitter)
    {
        this.simplifier = simplifier;
        this.refitter = refitter;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Sparse collision indexing preserves crossings, exclusions and refitted bounds", () =>
        {
            var surface = new Surface();
            for (var face = 0; face < 128; face++)
            {
                var start = surface.Vertices.Count;
                var x = (face * 37 % 128) * 4d;
                surface.Vertices.Add([x, 0, 0]);
                surface.Vertices.Add([x + 1, 0, 0]);
                surface.Vertices.Add([x, 1, 0]);
                surface.Faces.Add([start, start + 1, start + 2]);
            }

            var source = new SurfaceCollapseTriangleSource(surface);
            using var index = new MutableTriangleIndex(source, default, null, null, sparseEdits: true);
            var excluded = new HashSet<int>();
            for (var face = 0; face < surface.Faces.Count; face++)
            {
                var x = surface.Vertices[face * 3][0] + .2;
                var crossing = new TriangleGeometry(new V3(x, .2, -1), new V3(x, .2, 1), new V3(x + .2, .2, 1));
                Check(index.Intersects(crossing, excluded), "Spatial ordering lost a face");
                excluded.Add(face);
                Check(!index.Intersects(crossing, excluded), "Exclusions must use the original face identity");
                excluded.Clear();

                for (var corner = 0; corner < 3; corner++)
                {
                    surface.Vertices[face * 3 + corner][2] = 5;
                }

                index.Update([face]);
                Check(!index.Intersects(crossing, excluded), "A moved face still blocked its former location");
                var moved = new TriangleGeometry(new V3(x, .2, 4), new V3(x, .2, 6), new V3(x + .2, .2, 6));
                Check(index.Intersects(moved, excluded), "Refitting failed to extend the parent bounds");
            }
        });
        tests.Run("Grouped collision searches respect exclusions, moved faces and large vertex fans", () =>
        {
            var surface = new Surface();
            for (var face = 0; face < 32; face++)
            {
                var start = surface.Vertices.Count;
                var x = face * 4d;
                surface.Vertices.Add([x, 0, 0]);
                surface.Vertices.Add([x + 1, 0, 0]);
                surface.Vertices.Add([x, 1, 0]);
                surface.Faces.Add([start, start + 1, start + 2]);
            }

            using var index = new MutableTriangleIndex(new SurfaceCollapseTriangleSource(surface), default);
            var excluded = new HashSet<int>();
            Span<TriangleGeometry> fan = stackalloc TriangleGeometry[17];
            fan.Fill(new TriangleGeometry(new V3(-2, 0, 1), new V3(-1, 0, 1), new V3(-1, 1, 1)));
            var crossing = new TriangleGeometry(new V3(124.2, .2, -1), new V3(124.2, .2, 1), new V3(124.4, .2, 1));
            fan[15] = crossing;
            Check(!index.IntersectsAny(fan[..15], excluded), "Separated faces should be accepted");
            Check(index.IntersectsAny(fan[..16], excluded), "The final face in a group crosses the far leaf");
            Check(index.IntersectsAny(fan, excluded), "A high-valence fan must still test every face");
            excluded.Add(31);
            Check(!index.IntersectsAny(fan[..16], excluded), "A replaced face must not block its own edit");
            excluded.Clear();
            for (var vertex = 93; vertex < 96; vertex++)
            {
                surface.Vertices[vertex][2] = 2;
            }

            index.Update([31]);
            Check(!index.IntersectsAny(fan[..16], excluded), "Moved geometry must no longer obstruct the fan");
        });
        tests.Run("Simplification preserves separation between the two sides of a thin curved surface", () =>
        {
            var source = ThinSurfaceFixture.Create();
            Check(!Intersects(source), "The input shell must not intersect itself");
            foreach (var target in new[] { 128, 512 })
            {
                var result = simplifier.Reduce(source, target, default);
                Check(result.Faces.Count == target, "The collision guard must still simplify this fixture to its budget");
                Check(!Intersects(result), "Simplification pushed one side of the shell through the other");
            }
        });
        tests.Run("Parallel simplification protects triangles spanning region boundaries without a global retry", () =>
        {
            var source = ThinSurfaceFixture.Create();
            var updates = new List<OperationProgress>();
            var result = ParallelMeshCollapse.Reduce(new EdgeCollapse(), source, 256, default, 0, null, null, updates.Add, 3, 3);
            Check(result.Faces.Count < source.Faces.Count / 2, "Collision protection prevented useful simplification");
            Check(!Intersects(result), "Independent region edits introduced an intersection at their join");
            Check(!updates.Any(update => update.Message.Contains("Retrying", StringComparison.Ordinal)),
                "Fixed crossing faces and confined regional edits must avoid a whole-mesh retry");
        });
        tests.Run("Paged parallel simplification updates collision bounds as triangles move and disappear", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "echo-collision-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var data = new BulkDataSession(65536, 0);
                using var work = new WorkBuffers(data, directory);
                var result = ParallelMeshCollapse.Reduce(new EdgeCollapse(), ThinSurfaceFixture.Create(16), 128,
                    default, 0, null, work, null, 3, 3);
                Check(result.Faces.Count < 512 && !Intersects(result), "Paged collision tracking lost a moved surface");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        });
        tests.Run("Region validation distinguishes existing local overlaps from new cross-region intersections", () =>
        {
            var source = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [.1, .1, 0], [1.1, .1, 0], [.1, 1.1, 0],
                    [1.05, 0, 0], [1.1, 0, 0], [1.1, .05, 0]],
                Faces = [[0, 1, 2], [3, 4, 5], [6, 7, 8]]
            };
            var first = new CollapseRegionBounds(0, 2, new V3(0, 0, 0), new V3(1.1, 1.1, 0));
            var second = new CollapseRegionBounds(2, 1, new V3(1.05, 0, 0), new V3(1.1, .05, 0));
            Check(Intersects(source), "This fixture needs a pre-existing overlap inside its first region");
            Check(!RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null),
                "A pre-existing local overlap must not discard safe parallel results");

            source.Vertices[6] = [.2, .2, -1];
            source.Vertices[7] = [.2, .8, -1];
            source.Vertices[8] = [.2, .2, 1];
            second = new CollapseRegionBounds(2, 1, new V3(.2, .2, -1), new V3(.2, .8, 1));
            Check(RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null),
                "Cross-region intersections must still reject the joined result");
        });
        tests.Run("Region validation ignores only pairs whose geometry is unchanged", () =>
        {
            var source = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [.2, .2, -1], [.2, .8, -1], [.2, .2, 1]],
                Faces = [[0, 1, 2], [3, 4, 5]]
            };
            var first = new CollapseRegionBounds(0, 1, new V3(0, 0, 0), new V3(1, 1, 0));
            var second = new CollapseRegionBounds(1, 1, new V3(.2, .2, -1), new V3(.2, .8, 1));
            Check(!RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [true, true]),
                "An unchanged input intersection must not trigger a full serial retry");
            Check(RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [true, false]),
                "An edited second region must still be checked against unchanged geometry");
            Check(RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [false, true]),
                "An edited first region must still be checked against unchanged geometry");
        });
        tests.Run("Existing boundary contact does not discard unchanged parallel regions", () =>
        {
            // Adjacent triangles from an extracted surface that the conservative
            // intersection predicate classifies as contact across the partition.
            var source = new Surface
            {
                Vertices =
                [
                    [13.610558916263226, 6.720397653542302, -69.38065398778085],
                    [13.643761162813865, 6.772082972969996, -69.31426101745761],
                    [13.64413852459577, 6.772082972969996, -69.3470743794483],
                    [13.610558916263226, 6.720659619631436, -69.36568437079616]
                ],
                Faces = [[0, 1, 2], [0, 3, 1]]
            };
            var updates = new List<OperationProgress>();
            Check(Intersects(source), "This fixture must exercise conservative input contact detection");
            var result = ParallelMeshCollapse.Reduce(new EdgeCollapse(), source, 1, default, 0, null, null, updates.Add, 2, 2);
            Check(result.Faces.Count > 0, "The surface must survive simplification");
            Check(!updates.Any(update => update.Message.Contains("Retrying", StringComparison.Ordinal)),
                "Unchanged boundary contact caused the expensive whole-source retry");
        });
        tests.Run("Collapse preservation flags describe geometry and connectivity", () =>
        {
            var source = ThinSurfaceFixture.Create(16);
            var offset = source.Vertices.Count;
            source.Vertices.Add([10, 10, 10]);
            source.Vertices.Add([11, 10, 10]);
            source.Vertices.Add([10, 11, 10]);
            source.Faces.Add([offset, offset + 1, offset + 2]);
            var locked = Enumerable.Range(0, source.Vertices.Count).Select(index => index >= offset).ToArray();
            var unchanged = new List<bool>();
            var result = new EdgeCollapse().ReduceCore(source, 128, default, lockedVertices: locked,
                outputUnchangedFaces: unchanged);
            Check(unchanged.Count == result.Faces.Count, "Preservation flags must follow the compacted faces");
            Check(unchanged.Any(value => value) && unchanged.Any(value => !value),
                "This fixture must exercise both preserved and edited faces");
            var original = new SurfaceCollapseTriangleSource(source);
            var originalTriangles = Enumerable.Range(0, original.Count).Select(original.Read).ToHashSet();
            var reduced = new SurfaceCollapseTriangleSource(result);
            for (var face = 0; face < result.Faces.Count; face++)
            {
                Check(!unchanged[face] || originalTriangles.Contains(reduced.Read(face)),
                    "An edited triangle was incorrectly marked as unchanged");
            }
        });
        tests.Run("Detail refitting stops before penetrating another part of the surface", () =>
        {
            var source = new Surface
            {
                Vertices = [[-1, -1, 0], [1, -1, 0], [1, 1, 0], [-1, 1, 0], [0, 0, 0],
                    [-.8, -.8, .1], [.8, -.8, .1], [0, .8, .1]],
                Faces = [[0, 1, 4], [1, 2, 4], [2, 3, 4], [3, 0, 4], [5, 7, 6]]
            };
            var observed = new Surface
            {
                Vertices = source.Vertices.Take(5).Select(point => new[] { point[0], point[1], .2 }).ToArray(),
                Faces = source.Faces.Take(4).ToArray()
            };
            Check(!Intersects(source), "The original surface and blocker must be disjoint");
            var unconstrained = new Surface
            {
                Vertices = source.Vertices.Select(point => point.ToArray()).ToArray(),
                Faces = source.Faces
            };
            unconstrained.Vertices[4][2] = .2;
            Check(Intersects(unconstrained), "Moving to the observation must cross the blocker in this fixture");
            var result = refitter.Refit(source, observed, .3, default);
            Check(result.Vertices[4][2] > 0 && result.Vertices[4][2] <= .1 + 1e-8,
                $"Refitting must retain a safe partial improvement instead of crossing the blocker (height {result.Vertices[4][2]:R})");
            Check(!Intersects(result), "Normal preservation alone allowed a refitted face through its neighbour");
            Check(source.Vertices[4][2] == 0, "Refitting changed its input surface");
        });
    }

    // Use the existing meshing predicate independently of the new mutable index.
    private bool Intersects(Surface surface)
    {
        var reader = new SurfaceGeometryReader(surface);
        var triangles = Enumerable.Range(0, surface.Faces.Count).Select(face => reader.Triangle(reader.Face(face))).ToArray();
        for (var first = 0; first < triangles.Length; first++)
        {
            var a = triangles[first];
            var low = a.Minimum;
            var high = a.Maximum;
            for (var second = first + 1; second < triangles.Length; second++)
            {
                var b = triangles[second];
                var otherLow = b.Minimum;
                var otherHigh = b.Maximum;
                var overlapsX = low.X <= otherHigh.X && high.X >= otherLow.X;
                var overlapsY = low.Y <= otherHigh.Y && high.Y >= otherLow.Y;
                var overlapsZ = low.Z <= otherHigh.Z && high.Z >= otherLow.Z;
                var overlaps = overlapsX && overlapsY && overlapsZ;
                if (overlaps && SurfaceTriangleIntersection.Intersects(a, b))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
