using Echo.Geometry;
using Echo.Meshing;
using Echo.Meshing.Geometry;
using Echo.Meshing.Repair;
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

    private DepthView[] PlaneViews(params float[] depths)
    {
        return depths.Select((z, index) => new DepthView(
            new Photo { Width = 32, Height = 32, FocalPixels = 100 },
            new CameraPose { Centre = [(index - 2) * .1, 0, 0], FocalPixels = 100 },
            new DepthMap { Width = 32, Height = 32, Depth = Enumerable.Repeat(z, 1024).ToArray() })).ToArray();
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Depth refitting follows the consensus plane and ignores an occluder", () =>
        {
            var point = new V3(0, 0, 10);
            var normal = new V3(0, 0, -1);
            var views = PlaneViews(10.04f, 10.04f, 10.04f, 8f, 9.94f);
            var step = DepthSurfaceFit.Step(point, normal, views, .05, .01);
            Check(step.HasValue && Math.Abs(step.Value.Z - .04) < .00001, "Refit missed the visible plane");
            Check(DepthSurfaceFit.Step(point, normal * -1, views, .05, .01) == null, "Back-facing support moved the mesh");
        });

        tests.Run("Depth refitting rejects split layers, free space and sparse support", () =>
        {
            var point = new V3(0, 0, 10);
            var normal = new V3(0, 0, -1);
            var layers = PlaneViews(9.96f, 9.96f, 10.08f, 10.08f);
            var free = PlaneViews(10.04f, 10.04f, 10.04f, 12, 12, 12);
            Check(DepthSurfaceFit.Step(point, normal, layers, .05, .01) == null, "Split layers created a false sheet");
            Check(DepthSurfaceFit.Step(point, normal, free, .05, .01) == null, "Contradictory views were ignored");
            Check(DepthSurfaceFit.Step(point, normal, PlaneViews(10.04f, 10.04f, 0), .05, .01) == null,
                "Missing depth was counted as support");
        });

        tests.Run("Small fan sets preserve order through overflow and reuse", () =>
        {
            var values = new LocalSet<int>();
            for (var pass = 0; pass < 2; pass++)
            {
                for (var index = 0; index < 64; index++)
                {
                    Check(values.Add(index) && !values.Add(index), "Duplicate fan entry");
                    Check(values.Items[index] == index && values.Contains(index), "Changed fan order");
                }

                values.Clear();
                Check(!values.Contains(0), "Stale neighbour after reuse");
            }
        });
        tests.Run("Fan scratch preserves edits beyond stack capacity", () =>
        {
            using var fan = new FanBuffer<int>(stackalloc int[2]);
            for (var value = 0; value < 100; value++)
            {
                fan.Add(value);
            }

            Check(fan.Items.Length == 100 && fan.Items[1] == 1 && fan.Items[99] == 99, "Lost fan entries during growth");
            fan.Clear();
            fan.Add(12);
            Check(fan.Items.Length == 1 && fan.Items[0] == 12, "Rental leaked a previous edit");
        });
        tests.Run("Recover only conflicting slabs and verify the final surface", () =>
        {
            var source = ContactSlabs();
            var updates = new List<OperationProgress>();
            var reduced = ParallelMeshCollapse.Reduce(new EdgeCollapse(), source, source.Faces.Count, default,
                .01, null, null, updates.Add, 4, 2);
            Check(updates.Count(update => update.Message.StartsWith("Retrying region ", StringComparison.Ordinal)) == 2,
                "Only the centre slabs should be replayed");
            Check(updates.Any(update => update.Message.StartsWith("Validating all edited", StringComparison.Ordinal)),
                "Recovered output escaped global validation");
            Check(!updates.Any(update => update.Message.Contains("shared collision index", StringComparison.Ordinal)),
                "Protected slabs should resolve the conflict");
            Check(reduced.Faces.Count < source.Faces.Count, "Unrelated regions should retain their simplification");
        });
        tests.Run("Paged recovery preserves locked vertices, tolerances and ownership", () =>
        {
            var source = ContactSlabs();
            var directory = Path.Combine(Path.GetTempPath(), "echo-retry-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var data = new BulkDataSession(65536, 0);
                using var work = new WorkBuffers(data, directory);
                var updates = new List<OperationProgress>();
                var locked = new bool[source.Vertices.Count];
                locked[12] = true;
                var limits = new double[locked.Length];
                limits.AsSpan().Fill(.01);
                limits[87] = 0;
                var result = ParallelMeshCollapse.Reduce(new EdgeCollapse(), source, source.Faces.Count, default,
                    0, limits, work, updates.Add, 4, 1, locked);
                Check(updates.Any(update => update.Message.StartsWith("Validating all edited", StringComparison.Ordinal)),
                    "Paged reduction bypassed recovery");
                Check(result.Vertices.Any(vertex => vertex.SequenceEqual(source.Vertices[12])), "Lost locked vertex");
                Check(result.Vertices.Any(vertex => vertex.SequenceEqual(source.Vertices[87])), "Lost zero-tolerance vertex");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        });
        tests.Run("Shifted finishing preserves source locks and geometry across worker counts", () =>
        {
            var region = new CollapseRegion(null, true);
            const int width = 21;
            for (var y = 0; y < width; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var a = y * width + x;
                    region.Vertices.Add(new V3(x, y, 0));
                    region.OriginalVertices.Add(a);
                    region.Tolerances!.Add(a == 180 ? 0 : .01);
                    if (x < width - 1 && y < width - 1)
                    {
                        region.Faces.Add(new FaceVertices(a, a + 1, a + width));
                        region.Faces.Add(new FaceVertices(a + width, a + 1, a + width + 1));
                    }
                }
            }

            var collapse = new EdgeCollapse();
            region.RestoreOriginal(collapse, default);
            var locks = new bool[region.Vertices.Count];
            locks[220] = true;
            var input = new JoinedMesh([region], locks.Length, true, locks, null, default, null, new bool[1]);
            Surface Finish(int workers)
            {
                return ParallelMeshCollapse.TryFinish(collapse, input, region.Faces.Count, default, 0, null, null, 4, workers, null)
                    ?? throw new InvalidOperationException("Planar sweep was rejected");
            }

            var serial = Finish(1);
            var parallel = Finish(4);
            Check(parallel.Faces.Count < region.Faces.Count, "No edges collapsed");
            Check(SimplificationGeometry.Vertices(serial).SequenceEqual(SimplificationGeometry.Vertices(parallel)), "Vertex mismatch");
            Check(SimplificationGeometry.Faces(serial).SequenceEqual(SimplificationGeometry.Faces(parallel)), "Face mismatch");
            Check(SimplificationGeometry.Vertices(parallel).Contains(region.Vertices[220]), "Lost lock across the shifted join");
            Check(SimplificationGeometry.Vertices(parallel).Contains(region.Vertices[180]), "Lost zero tolerance across the shifted join");
            Check(!RegionCollisionValidation.HasEditedIntersections(parallel, new bool[parallel.Faces.Count], default, null),
                "Shifted sweep introduced a crossing");
        });
        tests.Run("Local protection leaves unrelated faces along the same seam free", () =>
        {
            var region = new CollapseRegion(null, false);
            foreach (var y in new[] { 0, 10 })
            {
                var start = region.Vertices.Count;
                region.Vertices.Add(new V3(0, y, 0));
                region.Vertices.Add(new V3(1, y, 0));
                region.Vertices.Add(new V3(0, y + 1, 0));
                region.Faces.Add(new FaceVertices(start, start + 1, start + 2));
                region.Locked.Add(false);
                region.Locked.Add(false);
                region.Locked.Add(false);
            }

            var seam = new SeamConflicts();
            seam.Record(new TriangleGeometry(region.Vertices[0], region.Vertices[1], region.Vertices[2]));
            var constraint = new CollapseRegionConstraint(0, 0, 2, 0, 2, null!);
            region.PrepareRetry(constraint, default, seam);
            Check(region.Locked.SequenceEqual([true, true, true, false, false, false]), "Local retry froze both patches");
            region.PrepareRetry(constraint, default);
            Check(region.Locked.All(value => value), "Wide retry missed part of the seam");
        });
        tests.Run("Restoring a region retains source constraints without collapsing faces", () =>
        {
            var region = new CollapseRegion(null, true);
            region.Vertices.Add(new V3(0, 0, 0));
            region.Vertices.Add(new V3(1, 0, 0));
            region.Vertices.Add(new V3(0, 1, 0));
            region.Faces.Add(new FaceVertices(0, 1, 2));
            region.Tolerances!.Add(0);
            region.Tolerances.Add(.1);
            region.Tolerances.Add(.2);
            region.RestoreOriginal(new EdgeCollapse(), default);
            Check(region.OutputVertices.SequenceEqual(new[] { 0, 1, 2 }), "Original mapping lost");
            Check(region.OutputTolerances!.SequenceEqual(region.Tolerances), "Tolerance lost");
            Check(region.UnchangedFaces.Single() && region.OutputStates.All(state => state.PlaneCount == 1),
                "Restored geometry needs original preservation flags and face quadrics");
            Check(region.OutputStates[0][0] > 0, "Boundary constraints lost");
        });
        tests.Run("Widespread region conflicts get protected retries before fallback", () =>
        {
            var source = ContactSlabs();
            var updates = new List<OperationProgress>();
            var result = ParallelMeshCollapse.Reduce(new EdgeCollapse(), source, source.Faces.Count, default,
                .01, null, null, updates.Add, 2, 1);
            Check(updates.Count(update => update.Message.StartsWith("Retrying region ", StringComparison.Ordinal)) == 2,
                "Both conflicting regions must receive a protected retry");
            Check(!updates.Any(update => update.Message.Contains("shared collision index", StringComparison.Ordinal)),
                "Recoverable conflicts must not restart the entire simplification");
            Check(result.Faces.Count <= source.Faces.Count, "Recovery added geometry");
        });
        tests.Run("Wide collision traversal agrees with a direct scan after batched changes", () =>
        {
            foreach (var size in new[] { 0, 6, 7, 13, 24, 25, 27, 101, 517 })
            {
                CheckCollisionTraversal(size, false);
                CheckCollisionTraversal(size, true);
            }
        });
        tests.Run("Collision node records round-trip internal and leaf ranges", () =>
        {
            var codec = new TriangleCollisionNodeCodec();
            Span<byte> bytes = stackalloc byte[codec.Size];
            foreach (var count in new[] { -4, -2, 1, 6 })
            {
                var node = new TriangleCollisionNode(new V3(-1e8, .25, -1e-8), new V3(.3, 1e9, 4), 98765, count, 42, 0x102030405060UL);
                codec.Encode(node, bytes);
                Check(codec.Decode(bytes) == node, "Collision node changed during paging");
            }
        });
        tests.Run("Dense subtree caches preserve face identity across partitions and updates", () =>
        {
            var surface = new Surface();
            const int faceCount = 8209;
            for (var face = 0; face < faceCount; face++)
            {
                var start = surface.Vertices.Count;
                var x = face * 317 % faceCount * 3d;
                surface.Vertices.Add([x, 0, 0]);
                surface.Vertices.Add([x + 1, 0, 0]);
                surface.Vertices.Add([x, 1, 0]);
                surface.Faces.Add([start, start + 1, start + 2]);
            }

            var source = new SurfaceCollapseTriangleSource(surface);
            using var index = new MutableTriangleIndex(source, default);
            var excluded = new HashSet<int>();
            for (var face = 0; face < surface.Faces.Count; face += 7)
            {
                var start = face * 3;
                var x = surface.Vertices[start][0] + .1;
                var probe = new TriangleGeometry(new V3(x, .1, -1), new V3(x, .1, 1), new V3(x + .2, .1, 1));
                Check(index.Intersects(probe, excluded), "Missing cached face");
                excluded.Add(face);
                Check(!index.Intersects(probe, excluded), "Invalid face identity after partition");
                excluded.Clear();
                for (var corner = 0; corner < 3; corner++)
                {
                    surface.Vertices[start + corner][2] = 3;
                }

                index.Update([face]);
                var moved = new TriangleGeometry(new V3(x, .1, 2), new V3(x, .1, 4), new V3(x + .2, .1, 4));
                Check(index.Intersects(moved, excluded), "Temporary cache index leaked into leaf lookup");
            }
        });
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
            Check(!RegionCollisionValidation.HasEditedIntersections(source, [true, true], default, null),
                "Global validation rejected unchanged source contact");
            Check(RegionCollisionValidation.HasEditedIntersections(source, [true, false], default, null),
                "Global validation missed an edited crossing");
            Check(!RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [true, true]),
                "An unchanged input intersection must not trigger a full serial retry");
            Check(RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [true, false]),
                "An edited second region must still be checked against unchanged geometry");
            Check(RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [false, true]),
                "An edited first region must still be checked against unchanged geometry");

            Span<bool> conflicts = stackalloc bool[2];
            RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [true, false], conflicts);
            Check(!conflicts[0] && conflicts[1], "Recovery would rerun an unchanged first slab");
            SeamConflicts[] seams = [new(), new()];
            RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [false, true], conflicts, seams);
            Check(seams[0].IsLocal && !seams[1].IsLocal, "Expected a witness only on the edited side");
            Check(conflicts[0] && !conflicts[1], "Recovery would rerun an unchanged second slab");
            RegionCollisionValidation.HasIntersections(source, [first, second], default, null, null, [false, false], conflicts);
            Check(conflicts[0] && conflicts[1], "Both edited slabs must participate in recovery");
        });
        tests.Run("Frozen collapse tree validates current slots before output compaction", () =>
        {
            var original = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [.2, .2, -1], [.2, .8, -1], [.2, .2, 1]],
                Faces = [[0, 1, 2], [3, 4, 5]]
            };
            var source = new SurfaceCollapseTriangleSource(original);
            var vertices = SimplificationGeometry.Vertices(original).Select(point => new Vertex { Position = point }).ToList();
            var faces = SimplificationGeometry.Faces(original).ToList();
            bool[] removed = [false, false];
            using var guard = new CollapseCollisionGuard(vertices, faces, removed, default, null, null, null, false);
            var preserved = new RecoveryValidation([true, true], 2);
            Check(!guard.HasEditedIntersections(source, preserved, default), "Rejected a preserved contact");
            Check(guard.HasEditedIntersections(source, new RecoveryValidation([false, true], 2), default), "Lost an inherited edit");
            vertices[5] = new Vertex { Position = new V3(.2, .2, 2) };
            guard.Rebuild(default);
            Check(guard.HasEditedIntersections(source, preserved, default), "Missed a moved face");
            removed[0] = true;
            guard.Rebuild(default);
            Check(!guard.HasEditedIntersections(source, preserved, default), "Kept a deleted face");
        });
        tests.Run("Parallel recovery validation checks the final partial block against preserved geometry", () =>
        {
            var surface = new Surface();
            const int count = 65537;
            for (var index = 0; index < count; index++)
            {
                var x = index * 2;
                surface.Vertices.Add([x, 0, 0]);
                surface.Vertices.Add([x + 1, 0, 0]);
                surface.Vertices.Add([x, 1, 0]);
                surface.Faces.Add([index * 3, index * 3 + 1, index * 3 + 2]);
            }

            var unchanged = new bool[count];
            Check(!RegionCollisionValidation.HasEditedIntersections(surface, unchanged, default, null, 4),
                "Parallel checks reported a spurious crossing");
            Array.Fill(unchanged, true);
            surface.Vertices[^3] = [.2, .2, -1];
            surface.Vertices[^2] = [.2, .8, -1];
            surface.Vertices[^1] = [.2, .2, 1];
            unchanged[^1] = false;
            Check(RegionCollisionValidation.HasEditedIntersections(surface, unchanged, default, null, 4),
                "Crossing in the final block was missed");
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
                output: new CollapseOutput { UnchangedFaces = unchanged });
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

    private void CheckCollisionTraversal(int size, bool sparse)
    {
        var vertices = new List<Echo.Simplification.Vertex>();
        var faces = new List<FaceVertices>();
        var removed = new bool[size];
        var random = new Random(7221 + size);
        V3 Point() => new(random.NextDouble() * 4, random.NextDouble() * 4, random.NextDouble() * 4);
        for (var face = 0; face < size; face++)
        {
            var first = vertices.Count;
            var origin = Point();
            vertices.Add(new Echo.Simplification.Vertex { Position = origin });
            vertices.Add(new Echo.Simplification.Vertex { Position = origin + new V3(1, 0, 0) });
            vertices.Add(new Echo.Simplification.Vertex { Position = origin + new V3(0, 1, 0) });
            faces.Add(new FaceVertices(first, first + 1, first + 2));
        }

        var source = new CollapseTriangleSource(vertices, faces, removed);
        using var index = new MutableTriangleIndex(source, default, null, null, sparse);
        var changed = new HashSet<int>();
        var excluded = new HashSet<int>();
        Span<TriangleGeometry> queries = stackalloc TriangleGeometry[5];
        for (var round = 0; round < 4; round++)
        {
            changed.Clear();
            excluded.Clear();
            for (var face = 0; face < size; face++)
            {
                if (face % 5 == round)
                {
                    excluded.Add(face);
                }

                if (round == 0 || removed[face])
                {
                    continue;
                }

                if (round == 3 || face % 7 == round)
                {
                    removed[face] = true;
                    changed.Add(face);
                }
                else if (face % 3 == round)
                {
                    for (var corner = 0; corner < 3; corner++)
                    {
                        var slot = face * 3 + corner;
                        var position = vertices[slot].Position;
                        vertices[slot] = new Echo.Simplification.Vertex { Position = position + new V3(0, 0, 8) };
                    }

                    changed.Add(face);
                }
            }

            index.Update(changed);
            for (var batch = 0; batch < 8; batch++)
            {
                var any = false;
                for (var query = 0; query < queries.Length; query++)
                {
                    var origin = Point() + new V3(0, 0, batch % 2 * 8);
                    var triangle = new TriangleGeometry(origin, origin + new V3(0, 0, 1), origin + new V3(.25, 0, 1));
                    queries[query] = triangle;
                    var expected = false;
                    for (var face = 0; face < size; face++)
                    {
                        if (excluded.Contains(face) || source.Read(face) is not { } other)
                        {
                            continue;
                        }

                        if (TriangleGeometryIntersection.Intersects(triangle, other))
                        {
                            expected = true;
                            break;
                        }
                    }

                    Check(index.Intersects(triangle, excluded) == expected, "Single query differed from a direct scan");
                    any |= expected;
                }

                Check(index.IntersectsAny(queries, excluded) == any, "Grouped query differed from a direct scan");
            }
        }
    }

    // The two central sheets are closer than the coplanar tolerance. Their
    // original contact is exempt, but independent edits must trigger recovery.
    private Surface ContactSlabs()
    {
        var surface = new Surface();
        foreach (var x in new[] { -10d, -1e-9, 1e-9, 10d })
        {
            var start = surface.Vertices.Count;
            for (var y = 0; y < 5; y++)
            {
                for (var z = 0; z < 5; z++)
                {
                    var a = start + y * 5 + z;
                    surface.Vertices.Add([x, y, z]);
                    if (y < 4 && z < 4)
                    {
                        surface.Faces.Add([a, a + 5, a + 6]);
                        surface.Faces.Add([a, a + 6, a + 1]);
                    }
                }
            }
        }

        return surface;
    }
}
