using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Photographs;
using Echo.Meshing.Repair;
using Echo.Meshing;
using Echo.Models;
using Echo.Simplification;
using Echo.Storage.Resources;

namespace Echo.Tests;

public sealed class MeshQualityTests
{
    private readonly IMeshBuilder meshes;
    private readonly IEdgeCollapse simplifier;

    public MeshQualityTests(IMeshBuilder meshes, IEdgeCollapse simplifier)
    {
        this.meshes = meshes;
        this.simplifier = simplifier;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Regional granularity follows mesh size independently of worker count", () =>
        {
            Check(CollapsePartitions.RegionCount(524287) == 1, "Small meshes must stay serial");
            Check(CollapsePartitions.RegionCount(4194304) == 16, "Small regional meshes acquired extra seams");
            Check(CollapsePartitions.RegionCount(33554432) == 32, "Large meshes still have a fixed 16-region ceiling");
            Check(CollapsePartitions.RegionCount(84000000) == 64, "Large scans must bound region overhead");
        });
        tests.Run("Regional worker admission respects memory and uses additional CPUs when affordable", () =>
        {
            Span<long> estimates = stackalloc long[16];
            estimates.Fill(1048576L);
            Check(CollapseWorkerPlanning.Workers(estimates, 18, 32 * 1048576L) == 16, "An eight-worker cap remains");
            Check(CollapseWorkerPlanning.Workers(estimates, 18, 8 * 1048576L) == 7, "Worker admission ignored memory headroom");
            Check(CollapseWorkerPlanning.Workers(estimates, 18, 65536) == 1, "Oversized regions must retain a paged fallback");
            Check(CollapseWorkerPlanning.Workers(estimates, 3, long.MaxValue) == 3, "The caller's worker limit was exceeded");
        });
        tests.Run("Regional scheduling fits small regions around larger ones and isolates oversized work", () =>
        {
            ReadOnlySpan<long> sizes = [11, 6, 5, 2, 1];
            Span<int> pending = [0, 1, 2, 3, 4];
            Check(CollapseRegionScheduler.TakeNext(pending, sizes, 8, true) == 0, "Oversized region was starved");
            Check(CollapseRegionScheduler.TakeNext(pending[..4], sizes, -3, false) == -1, "Oversized job was not isolated");
            Check(CollapseRegionScheduler.TakeNext(pending[..4], sizes, 8, true) == 1, "Lost the largest pending region");
            Check(CollapseRegionScheduler.TakeNext(pending[..3], sizes, 2, false) == 3, "Smaller region did not use spare capacity");
            Check(CollapseRegionScheduler.TakeNext(pending[..2], sizes, 0, false) == -1, "Exceeded the remaining allowance");
            Check(CollapseRegionScheduler.TakeNext(pending[..2], sizes, 6, false) == 2, "Skipped a newly affordable region");
            Check(CollapseRegionScheduler.TakeNext(pending[..1], sizes, 1, false) == 4, "Lost the last region");
        });
        tests.Run("Regional scheduling runs each region once and drains workers before returning", () =>
        {
            using var schedule = new PooledBuffer<int>(16);
            using var estimates = new PooledBuffer<long>(16);
            var visits = new int[schedule.Count];
            for (var index = 0; index < schedule.Count; index++)
            {
                schedule[index] = index;
                estimates[index] = schedule.Count - index;
            }

            var active = 0L;
            CollapseRegionScheduler.Run(schedule, estimates, 4, 16, default, index =>
            {
                var total = Interlocked.Add(ref active, estimates[index]);
                Check(total <= 14 || total == estimates[index], "Concurrent allocations exceeded the allowance");
                Interlocked.Increment(ref visits[index]);
                Interlocked.Add(ref active, -estimates[index]);
            });
            Check(active == 0, "Outstanding work remains");
            foreach (var count in visits)
            {
                Check(count == 1, "A region was skipped or scheduled twice");
            }
        });
        tests.Run("Skewed scans use populated slabs and keep a continuous deterministic surface", () =>
        {
            var source = DetailSurface();
            var points = new V3[source.Vertices.Count];
            for (var i = 0; i < points.Length; i++)
            {
                var point = source.Vertices[i];
                if (point[0] == 30)
                {
                    point[0] = 100;
                }

                points[i] = new V3(point);
            }

            Span<double> cuts = stackalloc double[3];
            var axis = CollapsePartitions.Plan(points, 0, [0, 0, -1], [100, 20, 1], cuts, default);
            Check(axis == 0 && cuts[1] == 15, "The sparse tail still determines the split");
            var serial = ParallelMeshCollapse.Reduce((EdgeCollapse)simplifier, source, 400, default, .01, null, null, null, 2, 1);
            var parallel = ParallelMeshCollapse.Reduce((EdgeCollapse)simplifier, source, 400, default, .01, null, null, null, 2, 2);
            Check(EulerCharacteristic(parallel) == 1, "Adaptive boundaries opened a seam");
            Check(serial.Faces.Count == parallel.Faces.Count && serial.Vertices.Count == parallel.Vertices.Count, "Inconsistent mesh size");
            for (var i = 0; i < serial.Faces.Count; i++)
            {
                Check(serial.Faces[i].AsSpan().SequenceEqual(parallel.Faces[i]), "Worker count changed face indices");
                Check(Normal(parallel, parallel.Faces[i]).Z > 0, "Adaptive partition inverted a triangle");
            }

            for (var i = 0; i < serial.Vertices.Count; i++)
            {
                Check(serial.Vertices[i].AsSpan().SequenceEqual(parallel.Vertices[i]), "Worker count changed vertex positions");
            }
        });
        tests.Run("Region cuts avoid narrow slabs and fall back on coincident samples", () =>
        {
            var points = new V3[4096];
            for (var i = 0; i < points.Length; i++)
            {
                points[i] = new V3(i == 4095 ? 100 : i / 1024d, i % 64, 0);
            }

            Span<double> cuts = stackalloc double[5];
            var axis = CollapsePartitions.Plan(points, 0, [0, 0, 0], [100, 63, 0], cuts, default);
            Check(axis == 1 && cuts[2] == 31.5, "Dense thin slabs were preferred over a wider axis");
            Array.Clear(points);
            points[0] = new V3(100, 0, 0);
            axis = CollapsePartitions.Plan(points, 0, [0, 0, 0], [100, 0, 0], cuts, default);
            Check(axis == 0 && cuts.SequenceEqual([0d, 25, 50, 75, 100]), "Coincident cuts did not fall back");
        });
        tests.Run("Parallel collapse joins seams without holes and is deterministic across worker counts", () =>
        {
            var source = DetailSurface();
            var serial = ParallelMeshCollapse.Reduce((EdgeCollapse)simplifier, source, 200, default, .01, null, null, null, 4, 1);
            var parallel = ParallelMeshCollapse.Reduce((EdgeCollapse)simplifier, source, 200, default, .01, null, null, null, 4, 4);
            var baseline = simplifier.Reduce(source, 200, default, .01);
            Console.WriteLine($"  Region reduction: {parallel.Faces.Count} faces, peak {parallel.Vertices.Max(point => point[2]):F6}; serial baseline {baseline.Faces.Count} faces, peak {baseline.Vertices.Max(point => point[2]):F6}");
            Check(serial.Faces.Count == parallel.Faces.Count && serial.Vertices.Count == parallel.Vertices.Count, "Worker count changed mesh size");
            Check(serial.Vertices.Zip(parallel.Vertices).All(pair => pair.First.SequenceEqual(pair.Second))
                && serial.Faces.Zip(parallel.Faces).All(pair => pair.First.SequenceEqual(pair.Second)), "Scheduling changed the deterministic mesh");
            Check(EulerCharacteristic(parallel) == 1 && parallel.Faces.All(face => Normal(parallel, face).Z > 0), "Region joining introduced holes or inverted faces");
            Check(parallel.Faces.Count <= 200 && parallel.Vertices.Max(point => point[2]) > .7, "Parallel reduction missed the ceiling or removed high-relief detail");
            Check(source.Faces.Count == 1200, "Parallel simplification mutated its source");
        });
        tests.Run("Initial candidate batches retain serial queue order across equal costs and partial tails", () =>
        {
            const int side = 151;
            var source = new Surface();
            for (var i = 0; i < side * side; i++)
            {
                source.Vertices.Add([i % side, i / side, 0]);
                if (i >= side && i % side != 0)
                {
                    source.Faces.Add([i - side - 1, i - side, i]);
                    source.Faces.Add([i - side - 1, i, i - 1]);
                }
            }

            // An explicit all-false lock list selects the serial admission path.
            var target = source.Faces.Count - 256;
            var serial = simplifier.ReduceWithLockedVertices(source, target, new bool[source.Vertices.Count], default);
            var parallel = simplifier.Reduce(source, target, default);
            Check(serial.Faces.Count == parallel.Faces.Count && serial.Vertices.Count == parallel.Vertices.Count, "Size changed");
            Check(serial.Vertices.Zip(parallel.Vertices).All(pair => pair.First.SequenceEqual(pair.Second)), "Vertices changed");
            Check(serial.Faces.Zip(parallel.Faces).All(pair => pair.First.SequenceEqual(pair.Second)), "Triangle order changed");
        });
        tests.Run("Parallel collapse preserves protected vertices and supports cancellation", () =>
        {
            var source = DetailSurface();
            var tolerances = source.Vertices.Select(point => point[0] < 8 ? 0d : .1).ToArray();
            var reduced = ParallelMeshCollapse.Reduce((EdgeCollapse)simplifier, source, source.Faces.Count, default, 0,
                tolerances, null, null, 4, 4);
            foreach (var point in source.Vertices.Where(point => point[0] < 8))
            {
                Check(reduced.Vertices.Any(vertex => vertex.SequenceEqual(point)), "Parallel collapse moved a protected vertex");
            }

            Check(EulerCharacteristic(reduced) == 1, "Protected material boundaries developed holes");
            using var cancellation = new CancellationTokenSource();
            ExpectCancellation(() => ParallelMeshCollapse.Reduce((EdgeCollapse)simplifier, source, 200, cancellation.Token, .01,
                null, null, update =>
                {
                    if (update.Operation == "Parallel edge collapse")
                    {
                        cancellation.Cancel();
                    }
                }, 4, 4));
        });
        tests.Run("Textured collapse preserves shared borders and retains matching endpoint UVs", () =>
        {
            var source = DetailSurface();
            var uvs = source.Vertices.Select(point => new double[] { point[0] / 30, point[1] / 20 }).ToList();
            var maximumX = source.Vertices.Max(point => point[0]);
            var maximumY = source.Vertices.Max(point => point[1]);
            var locked = source.Vertices.Select(point =>
                point[0] == 0 || point[1] == 0 || point[0] == maximumX || point[1] == maximumY).ToArray();
            var exportedUvs = new List<double[]>();
            var reduced = simplifier.ReduceTextured(source, 300, uvs, locked, exportedUvs, default);
            Check(reduced.Faces.Count < source.Faces.Count, "Textured export did not reduce the mesh");
            Check(reduced.Vertices.Count == exportedUvs.Count, "Textured reduction lost UVs");
            var remaining = reduced.Vertices.Select(point => new V3(point)).ToHashSet();
            for (var index = 0; index < source.Vertices.Count; index++)
            {
                if (locked[index])
                {
                    Check(remaining.Contains(new V3(source.Vertices[index])), "A locked border vertex moved");
                }
            }

            for (var index = 0; index < reduced.Vertices.Count; index++)
            {
                var point = reduced.Vertices[index];
                Check(exportedUvs[index][0] == point[0] / 30 && exportedUvs[index][1] == point[1] / 20,
                    "An endpoint retained the other endpoint's UV");
            }

            Check(EulerCharacteristic(reduced) == 1 && reduced.Faces.All(face => Normal(reduced, face).Z > 0),
                "Textured reduction introduced holes or inverted faces");
        });
        tests.Run("Triangle search index agrees with direct geometry queries", () =>
        {
            var mesh = new Surface();
            var triangles = new List<SurfaceTriangle>();
            var random = new Random(818);
            for (var index = 0; index < 250; index++)
            {
                var start = mesh.Vertices.Count;
                var x = random.NextDouble() * 10;
                var y = random.NextDouble() * 10;
                var z = random.NextDouble();
                mesh.Vertices.Add([x, y, z]);
                mesh.Vertices.Add([x + .4, y, z + .1]);
                mesh.Vertices.Add([x, y + .4, z - .1]);
                mesh.Faces.Add([start, start + 1, start + 2]);
                triangles.Add(new SurfaceTriangle(new V3(mesh.Vertices[start]), new V3(mesh.Vertices[start + 1]), new V3(mesh.Vertices[start + 2])));
            }

            using var search = new SurfaceTriangleIndex(mesh, default);
            for (var query = 0; query < 100; query++)
            {
                var point = new V3(random.NextDouble() * 10, random.NextDouble() * 10, random.NextDouble());
                var expected = triangles.Select(triangle => SurfaceTriangleIntersection.Closest(point, triangle))
                    .Min(position => (point - position).Dot(point - position));
                Check(Math.Abs(search.Nearest(point, 100).DistanceSquared - expected) < 1e-12, "Indexed nearest surface changed");
                var end = point + new V3(0, 0, -2);
                Check(search.HasOccluder(point, end) == triangles.Any(triangle => SurfaceTriangleIntersection.Crosses(point, end, triangle)),
                    "Indexed visibility changed");
                var patch = new SurfaceTriangle(point, point + new V3(.5, 0, 0), point + new V3(0, .5, .5));
                Check(search.Intersects(patch) == triangles.Any(triangle => SurfaceTriangleIntersection.Intersects(patch, triangle)),
                    "Indexed triangle intersection changed");
            }
        });
        tests.Run("Hole repair reports bounded updates and the final boundary count", () =>
        {
            var mesh = new Surface();
            const int count = 1000;
            for (var index = 0; index < count; index++)
            {
                var start = mesh.Vertices.Count;
                mesh.Vertices.Add([index * 10, 0, 0]);
                mesh.Vertices.Add([index * 10 + 1, 0, 0]);
                mesh.Vertices.Add([index * 10, 1, 0]);
                mesh.Faces.Add([start, start + 1, start + 2]);
            }

            var updates = new List<OperationProgress>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            SurfaceHoleRepair.Fill(mesh, 1, default, progress: updates.Add);
            var repair = updates.Where(update => update.Operation == "Hole repair").ToArray();
            Check(repair.Last().Completed == count && repair.Last().Total == count, "Final examined boundaries were not reported");
            Check(repair.Length <= 2 + Math.Ceiling(clock.Elapsed.TotalSeconds * 8), "Boundary processing emitted per-item progress spam");
            Check(mesh.Faces.Count == count, "Outer boundaries were incorrectly filled");
        });
        tests.Run("Simplification reports preparation and compaction with real totals", () =>
        {
            var mesh = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [1, 1, 0], [0, 1, 0]],
                Faces = [[0, 1, 2], [0, 2, 3]]
            };
            var updates = new List<OperationProgress>();
            var reduced = simplifier.Reduce(mesh, 1, default, progress: updates.Add);
            Check(updates.Select(update => update.StepIndex).Distinct().SequenceEqual(Enumerable.Range(0, 9).Select(index => (int?)index)),
                "Preparation, quadrics, edges, constraints, ranking, collision indexing, collapse and output must be visible in order");
            Check(updates.All(update => update.Steps?.Length == 9), "Substage progress needs its complete plan");
            Check(updates.First().Completed == 0 && updates.First().Total == 4, "Vertex preparation has a known total");
            Check(updates.Any(update => update.Operation == "Index surface collisions" && update.Completed == 2 && update.Total == 2),
                "Collision indexing must report its completed triangle count");
            Check(updates.Any(update => update.Operation == "Collapse edges" && update.Total == null),
                "A changing candidate queue must not pretend to have a fixed total");
            Check(updates.Last().Completed == 2 && updates.Last().Total == 2, "Compaction must report completion");
            Check(updates.Last().Message.Contains($"{reduced.Faces.Count:N0} triangles remain", StringComparison.Ordinal), "The final face count was lost");
        });
        tests.Run("Simplification can be cancelled during candidate preparation", () =>
        {
            var mesh = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [1, 1, 0], [0, 1, 0]],
                Faces = [[0, 1, 2], [0, 2, 3]]
            };
            using var cancellation = new CancellationTokenSource();
            try
            {
                simplifier.Reduce(mesh, 1, cancellation.Token, progress: update =>
                {
                    if (update.Operation == "Rank collapse candidates")
                    {
                        cancellation.Cancel();
                    }
                });
                throw new InvalidOperationException("Cancellation was ignored during preparation");
            }
            catch (OperationCanceledException)
            {
                Check(mesh.Faces.Count == 2 && mesh.Vertices.Count == 4, "Cancellation mutated the saved source");
            }
        });
        tests.Run("Irregular holes requiring observations remain open until a support check is available", () =>
        {
            var height = Math.Sqrt(3) * 11.5 / 2;
            foreach (var support in new Func<V3, bool>?[] { null, _ => false, _ => true })
            {
                var mesh = new Surface
                {
                    Vertices = [[0, 0, 0], [11.5, 0, 0], [5.75, height, 0],
                        [-5.75, -height / 3, 0], [17.25, -height / 3, 0], [5.75, height * 5 / 3, 0]],
                    Faces = [[0, 3, 4], [0, 4, 1], [1, 4, 5], [1, 5, 2], [2, 5, 3], [2, 3, 0]]
                };
                // Every pair of inner vertices is within the 12-voxel limit,
                // but their radius about the mean exceeds 6 voxels.
                var originalArea = Area(mesh);
                var accepted = support?.Invoke(default) == true;
                SurfaceHoleRepair.Fill(mesh, 1, default, support);
                Check(EulerCharacteristic(mesh) == (accepted ? 1 : 0),
                    "The opening closes only when observed support is supplied and agrees");
                Check(Math.Abs(Area(mesh) - originalArea - (accepted ? 11.5 * height / 2 : 0)) < 1e-8,
                    "Missing or rejected observations preserve the opening and surrounding surface");
            }
        });
        tests.Run("Ground stitching bridges supported fragments with a manifold patch and bounded extent", () =>
        {
            foreach (var supported in new[] { true, false })
            {
                var mesh = new Surface
                {
                    Vertices = [[0, 0, 0], [1, 0, 0], [1, 0, 1], [0, 0, 1],
                        [3, 0, 0], [4, 0, 0], [4, 0, 1], [3, 0, 1]],
                    Faces = [[0, 2, 1], [0, 3, 2], [4, 6, 5], [4, 7, 6]]
                };
                GroundSurfaceCompletion.Fill(mesh, .5, _ => supported, default);
                Check(EulerCharacteristic(mesh) == (supported ? 1 : 2), "The bridge connects two patches without pinched or non-manifold edges");
                Check(Math.Abs(Area(mesh) - (supported ? 4 : 2)) < 1e-8, "Only the observed gap is filled; the footprint does not grow");
                Check(mesh.Vertices.Count == 8 && mesh.Faces.All(face => Normal(mesh, face).Y > 0),
                    "Ground completion uses existing boundary vertices and consistent upward winding");
            }
        });
        tests.Run("Ground stitching does not overlap a reverse-wound surface already inside a gap", () =>
        {
            var mesh = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [1, 0, 1], [0, 0, 1],
                    [3, 0, 0], [4, 0, 0], [4, 0, 1], [3, 0, 1],
                    [1.5, 0, .25], [2.5, 0, .25], [2.5, 0, .75], [1.5, 0, .75]],
                Faces = [[0, 2, 1], [0, 3, 2], [4, 6, 5], [4, 7, 6], [8, 9, 10], [8, 10, 11]]
            };
            GroundSurfaceCompletion.Fill(mesh, .5, _ => true, default);
            Check(mesh.Faces.Count == 6, "Existing surface blocks overlapping bridges regardless of winding");
        });
        tests.Run("Texture graph cuts match exhaustive binary energies and support long paths", () =>
        {
            var random = new Random(721);
            var cut = new BinaryCut(15);
            for (var sample = 0; sample < 40; sample++)
            {
                var count = 3 + sample % 5;
                cut.Reset(count);
                var keep = Enumerable.Range(0, count).Select(_ => random.NextDouble() * 3 - 1).ToArray();
                var change = Enumerable.Range(0, count).Select(_ => random.NextDouble() * 3 - 1).ToArray();
                var weights = new double[count, count];
                for (var node = 0; node < count; node++)
                {
                    cut.Unary(node, keep[node], change[node]);
                    for (var other = node + 1; other < count; other++)
                    {
                        weights[node, other] = random.NextDouble();
                        cut.Pair(node, other, weights[node, other], weights[node, other]);
                    }
                }

                double Energy(bool[] labels)
                {
                    var value = 0.0;
                    for (var node = 0; node < count; node++)
                    {
                        value += labels[node] ? change[node] : keep[node];
                        for (var other = node + 1; other < count; other++)
                        {
                            value += labels[node] == labels[other] ? 0 : weights[node, other];
                        }
                    }

                    return value;
                }
                var minimum = Enumerable.Range(0, 1 << count).Min(mask => Energy(Enumerable.Range(0, count).Select(bit => (mask & (1 << bit)) != 0).ToArray()));
                var labels = new bool[count];
                cut.Solve(labels, default);
                Check(Math.Abs(Energy(labels) - minimum) < 1e-8, "The cut gives the globally minimal binary energy");
            }

            var chain = new BinaryCut(20000);
            chain.Unary(0, 0, 2);
            chain.Unary(19999, 2, 0);
            for (var node = 0; node < 19999; node++)
            {
                chain.Pair(node, node + 1, 1, 1);
            }

            var result = new bool[20000];
            chain.Solve(result, default);
            Check(!result[0] && result[^1], "Long augmenting paths do not require recursive stack space");
        });
        tests.Run("Tetrahedral extraction resolves saddle cells and welds exact grid crossings", () =>
        {
            foreach (var saddle in new[] { false, true })
            {
                var volume = PlaneVolume();
                for (var index = 0; index < volume.Samples.Count; index++)
                {
                    var sample = volume.Samples[index];
                    sample.Distance = saddle ? sample.Z + ((sample.X + sample.Y) % 2 == 0 ? .8f : -.8f) - .25f : sample.Z;
                    volume.Samples[index] = sample;
                }

                var mesh = meshes.Extract(volume, default);
                Check(EulerCharacteristic(mesh) == 1, "Ambiguous cell faces must not create non-manifold edges or holes");
                Check(mesh.Faces.All(face => Normal(mesh, face).Length > 1e-10), "Exact grid crossings do not create degenerate triangles");
            }
        });
        tests.Run("Meshing repairs isolated depth gaps and enclosed holes without closing the outer boundary", () =>
        {
            foreach (var radius in new[] { 0, 1, 2 })
            {
                var volume = PlaneVolume();
                ((List<VolumeSample>)volume.Samples).RemoveAll(s => Math.Abs(s.X - 12) <= radius && Math.Abs(s.Y - 10) <= radius);
                var originalCount = volume.Samples.Count;
                var mesh = meshes.Extract(volume, default);
                Check(volume.Samples.Count == originalCount, "Repair must not mutate the persisted fusion input");
                Check(Math.Abs(Area(mesh) - 30 * 20) < 1e-6, "The small hole is filled without expanding the plane");
                Check(EulerCharacteristic(mesh) == 1, "The repaired plane is a disk");
                Check(mesh.Vertices.All(p => Math.Abs(p[2] - .25) < 1e-6), "Repairs follow the observed surface");
                Check(mesh.Faces.All(f => Normal(mesh, f).Z > 0), "Filled faces preserve winding and do not fold");
            }
        });
        tests.Run("Meshing leaves large unsupported gaps and open scan edges intact", () =>
        {
            var volume = PlaneVolume();
            ((List<VolumeSample>)volume.Samples).RemoveAll(s => s.X >= 10 && s.X <= 19 && s.Y >= 6 && s.Y <= 15);
            var mesh = meshes.Extract(volume, default);
            Check(EulerCharacteristic(mesh) == 0, "A large internal opening remains an opening");
            Check(Area(mesh) < 30 * 20 - 80, "Large missing areas are not fabricated");

            volume = PlaneVolume();
            ((List<VolumeSample>)volume.Samples).RemoveAll(s => s.X <= 2 && Math.Abs(s.Y - 10) <= 1);
            mesh = meshes.Extract(volume, default);
            Check(Area(mesh) < 30 * 20 - 3, "A notch connected to the outer edge is not capped");
        });
        tests.Run("Meshing removes tiny detached fragments without deleting the main surface", () =>
        {
            var volume = PlaneVolume();
            for (var x = 100; x <= 102; x++)
            {
                for (var y = 100; y <= 102; y++)
                {
                    for (var z = 0; z <= 2; z++)
                    {
                        var radius = new V3(x - 101, y - 101, z - 1).Length;
                        volume.Samples.Add(new VolumeSample { X = x, Y = y, Z = z, Distance = (float)(radius - .25), Views = 2 });
                    }
                }
            }

            var mesh = meshes.Extract(volume, default);
            Check(mesh.Vertices.All(point => point[0] <= 30), "Sub-voxel floating fragments are removed");
            Check(Math.Abs(Area(mesh) - 600) < 1e-6, "The main surface is unchanged");
        });
        tests.Run("Larger surface holes close only when depth observations support the patch interior", () =>
        {
            var project = new ProjectData();
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            foreach (var id in new[] { "a", "b" })
            {
                project.Images.Add(new Photo { Id = id, Width = 100, Height = 100, FocalPixels = 40 });
                scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [15, 10, -30] });
                maps.Add(new DepthMap { ImageId = id, Width = 100, Height = 100, Depth = Enumerable.Repeat(30.25f, 10000).ToArray() });
            }

            foreach (var supported in new[] { true, false })
            {
                var volume = PlaneVolume();
                ((List<VolumeSample>)volume.Samples).RemoveAll(s => s.X >= 10 && s.X <= 19 && s.Y >= 6 && s.Y <= 15);
                var mesh = meshes.Extract(volume, default);
                if (!supported)
                {
                    foreach (var map in maps)
                    {
                        Array.Fill(map.Depth, 20f);
                    }
                }

                meshes.FillHoles(project, scene, maps, mesh, 1, default);
                Check(EulerCharacteristic(mesh) == (supported ? 1 : 0), "Only a patch with agreeing measured depths closes the hole");
                if (supported)
                {
                    Check(Math.Abs(Area(mesh) - 600) < 1e-6, "The completed plane retains its exact area and outer boundary");
                }
            }
        });
        tests.Run("Adaptive simplification spends faces on curved regions even below the face ceiling", () =>
        {
            var source = DetailSurface();
            var reduced = simplifier.Reduce(source, 10000, default, .1);
            var flatFaces = reduced.Faces.Count(f => f.Average(v => reduced.Vertices[v][0]) < 12);
            var curvedFaces = reduced.Faces.Count(f => f.Average(v => reduced.Vertices[v][0]) > 18);
            Console.WriteLine($"  Adaptive mesh: {source.Faces.Count} → {reduced.Faces.Count} faces; flat {flatFaces}, curved {curvedFaces}");
            Check(reduced.Faces.Count < source.Faces.Count * .6, "Redundant geometry is removed below the ceiling");
            Check(curvedFaces > flatFaces * 3, "Curved areas retain substantially more polygons than flat areas");
            Check(EulerCharacteristic(reduced) == 1, "Adaptive reduction introduces no holes");
            Check(reduced.Faces.All(f => Normal(reduced, f).Z > 0), "Triangles remain consistently oriented");
            Check(reduced.Vertices.Max(p => p[2]) > .7, "The high-relief detail survives");
            Check(source.Faces.Count == 1200, "Simplification does not mutate the source mesh");
        });
        tests.Run("Adaptive simplification preserves a plane and small valid meshes can receive textures", () =>
        {
            var source = meshes.Extract(PlaneVolume(), default);
            var reduced = simplifier.Reduce(source, 10000, default, .1);
            Check(reduced.Faces.Count < 20, "A flat patch needs only a few faces");
            Check(Math.Abs(Area(reduced) - Area(source)) < 1e-6, "The silhouette and area remain intact");
            Check(EulerCharacteristic(reduced) == 1, "The simplified patch remains a disk");

            var project = new ProjectData
            {
                Images = [new Photo { Id = "a", Width = 100, Height = 100, FocalPixels = 20 }]
            };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "a", Centre = [15, 10, -30] }] };
            var map = new DepthMap { ImageId = "a", Width = 100, Height = 100, Depth = Enumerable.Repeat(30.25f, 10000).ToArray() };
            var textured = meshes.AssignCameras(project, scene, [map], reduced, default);
            Check(textured.Faces.Count == reduced.Faces.Count, "Valid low-polygon surfaces are not rejected by a face-count threshold");
        });
        tests.Run("Mesh repair and adaptive simplification respect cancellation", () =>
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            ExpectCancellation(() => meshes.Extract(PlaneVolume(), cancellation.Token));
            ExpectCancellation(() => simplifier.Reduce(DetailSurface(), 10000, cancellation.Token, .1));
        });
        tests.Run("Texture view selection makes coherent regions and cannot select an occluded camera", () =>
        {
            var surface = new Surface();
            for (var y = 0; y <= 12; y++)
            {
                for (var x = 0; x <= 12; x++)
                {
                    surface.Vertices.Add([(x - 6) * .1, (y - 6) * .1, (x + y) % 2 == 0 ? .01 : -.01]);
                }
            }

            for (var y = 0; y < 12; y++)
            {
                for (var x = 0; x < 12; x++)
                {
                    var a = y * 13 + x;
                    surface.Faces.Add([a, a + 1, a + 14]);
                    surface.Faces.Add([a, a + 14, a + 13]);
                }
            }

            var project = new ProjectData();
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            foreach (var id in new[] { "left", "right", "occluded" })
            {
                project.Images.Add(new Photo { Id = id, Width = 100, Height = 100, FocalPixels = id == "occluded" ? 200 : 100 });
                scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [id == "left" ? -4 : 4, 0, -30] });
                maps.Add(new DepthMap { ImageId = id, Width = 100, Height = 100, Depth = Enumerable.Repeat(id == "occluded" ? 10f : 30f, 10000).ToArray() });
            }

            var assigned = meshes.AssignCameras(project, scene, maps, surface, default);
            var topology = SurfaceTopologyBuilder.Build(assigned, default);
            var seams = Enumerable.Range(0, topology.Neighbours.Count).Count(slot => topology.Neighbours[slot] >= 0
                && assigned.SourceImages[slot / 3] != assigned.SourceImages[topology.Neighbours[slot]]);
            Console.WriteLine($"  Coherent source selection: {seams / 2} seams across {surface.Faces.Count} faces");
            Check(assigned.Faces.Count == surface.Faces.Count, "All visible faces retain a photograph");
            Check(!assigned.SourceImages.Contains("occluded"), "Smoothness cannot override occlusion");
            Check(seams < surface.Faces.Count / 3, "Noisy normals do not create alternating triangle colours");
        });
        tests.Run("Repaired faces use observed boundary support without treating occlusion as missing depth", () =>
        {
            var project = new ProjectData
            {
                Images = [new Photo { Id = "a", Width = 100, Height = 100, FocalPixels = 50 }]
            };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "a" }] };
            var map = new DepthMap { ImageId = "a", Width = 100, Height = 100, Depth = Enumerable.Repeat(10f, 10000).ToArray() };
            var surface = new Surface
            {
                Vertices = [[-4, -4, 10], [4, -4, 10], [4, 4, 10], [-4, 4, 10]],
                Faces = [[0, 1, 2], [0, 2, 3]]
            };
            foreach (var depth in new[] { 0f, 5f })
            {
                for (var y = 42; y <= 44; y++)
                {
                    for (var x = 55; x <= 57; x++)
                    {
                        map.Depth[y * 100 + x] = depth;
                    }
                }

                var assigned = meshes.AssignCameras(project, scene, [map], surface, default);
                Check(assigned.Faces.Count == (depth == 0 ? 2 : 1),
                    "Unknown central depth can use agreeing boundary depths; an observed occluder cannot");
            }
        });
        tests.Run("Simplification does not collapse a closed component into duplicate triangles", () =>
        {
            var tetrahedron = new Surface
            {
                Vertices = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]],
                Faces = [[0, 2, 1], [0, 1, 3], [0, 3, 2], [1, 2, 3]]
            };
            var reduced = simplifier.Reduce(tetrahedron, 1, default, 10);
            Check(reduced.Faces.Count == 4, "Topology takes precedence over an unreachable face budget");
            Check(EulerCharacteristic(reduced) == 2, "The closed component remains closed");
        });
    }

    private FusedVolume PlaneVolume()
    {
        var volume = new FusedVolume { VoxelSize = 1 };
        for (var x = 0; x <= 30; x++)
        {
            for (var y = 0; y <= 20; y++)
            {
                for (var z = -2; z <= 2; z++)
                {
                    volume.Samples.Add(new VolumeSample { X = x, Y = y, Z = z, Distance = z - .25f, Views = 3 });
                }
            }
        }

        return volume;
    }

    private Surface DetailSurface()
    {
        var surface = new Surface();
        for (var x = 0; x <= 30; x++)
        {
            for (var y = 0; y <= 20; y++)
            {
                var height = x <= 15 ? 0 : .8 * Math.Sin((x - 15) * .8) * Math.Sin(y * .6);
                surface.Vertices.Add([x, y, height]);
            }
        }

        for (var x = 0; x < 30; x++)
        {
            for (var y = 0; y < 20; y++)
            {
                var a = x * 21 + y;
                surface.Faces.Add([a, a + 21, a + 22]);
                surface.Faces.Add([a, a + 22, a + 1]);
            }
        }

        return surface;
    }

    private V3 Normal(Surface mesh, int[] face)
    {
        var a = new V3(mesh.Vertices[face[0]]);
        return (new V3(mesh.Vertices[face[1]]) - a).Cross(new V3(mesh.Vertices[face[2]]) - a);
    }

    private double Area(Surface mesh) => mesh.Faces.Sum(face => Normal(mesh, face).Length * .5);

    private int EulerCharacteristic(Surface mesh)
    {
        var edges = new Dictionary<string, int>();
        var used = new HashSet<int>();
        foreach (var face in mesh.Faces)
        {
            for (var corner = 0; corner < 3; corner++)
            {
                var a = face[corner];
                var b = face[(corner + 1) % 3];
                var key = $"{Math.Min(a, b)}:{Math.Max(a, b)}";
                edges[key] = edges.GetValueOrDefault(key) + 1;
                used.Add(a);
            }
        }

        Check(edges.Values.All(count => count <= 2), "No non-manifold edges are introduced");
        return used.Count - edges.Count + mesh.Faces.Count;
    }

    private void ExpectCancellation(Action action)
    {
        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new InvalidOperationException("Expected cancellation");
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
