using System.Security.Cryptography;
using Echo.Compute;
using Echo.Texturing;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Photographs;
using Echo.Meshing.Repair;
using Echo.Meshing.Topology;
using Echo.Meshing.Visibility;
using Echo.Meshing.Volumes;
using Echo.Meshing;
using Echo.Models;
using Echo.Simplification;
using Echo.Storage.Artifacts;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Tests;

public sealed class MeshingOptimizationTests
{
    private readonly IBulkArtifactStore artifacts;
    private readonly IArtifactWriteObserver writes;

    public MeshingOptimizationTests(IBulkArtifactStore artifacts, IArtifactWriteObserver writes)
    {
        this.artifacts = artifacts;
        this.writes = writes;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Straight voxel crossings emit two triangles while sharp bends retain their samples", VerifyAdaptiveCells);
        tests.Run("Planar corner and edge cuts drop the interior fan in every orientation", VerifyReducedFans);
        tests.Run("A cut across an edge retains bends beyond the voxel tolerance", () =>
        {
            var cut = new VolumeCornerCut(0, 6, 1, 3, 4, 2, 5);
            // y + z = 0.5 intersects the diagonal at t = 0.25. Moving just
            // the centre to t = 0.284 or 0.287 straddles the 0.05 voxel bound.
            float[] values = [-.5f, -.5f, .5f, .5f, .5f, .5f, 1.26f, 1.5f];
            Check(cut.CanRemoveCentre(values), "A small perturbation should retain the two-triangle cut");
            values[6] = 1.24f;
            Check(!cut.CanRemoveCentre(values), "The original fan must survive a displaced centre");
            values[6] = 1.5f;
            values[5] = .3f;
            Check(!cut.CanRemoveCentre(values), "A warped far corner must also widen the slab");
        });
        tests.Run("Adaptive cell faces weld closed surfaces for every corner sign pattern", VerifyAdaptiveWelds);
        tests.Run("Voxel welds survive collisions, incomplete cells and repeated exact zeros", VerifyWeldLifetime);
        tests.Run("Compact cell edges weld both orientations and keep every distinct corner pair", () =>
        {
            var codec = new VolumeEdgeRecordCodec();
            Span<byte> bytes = stackalloc byte[codec.Size];
            var origin = new Grid(int.MaxValue, int.MinValue, -1);
            var keys = new HashSet<VolumeEdge>();
            for (var i = 0; i < 8; i++)
            {
                var a = origin.Add(i & 1, (i >> 1) & 1, i >> 2);
                for (var j = i; j < 8; j++)
                {
                    var b = origin.Add(j & 1, (j >> 1) & 1, j >> 2);
                    var key = TetrahedralSurface.EdgeBetween(a, b);
                    Check(key == TetrahedralSurface.EdgeBetween(b, a), "Reversed edge generated a different identity");
                    Check(keys.Add(key), "Different zero crossings shared an edge identity");
                    codec.Encode(key, bytes);
                    Check(codec.Decode(bytes) == key, "A spilled cell edge changed identity");
                }
            }
        });
        tests.Run("Indexed fusion runs retain all axes, signed zeros, column gaps and ordered repairs", () => InDirectory(directory =>
        {
            foreach (var axis in Enum.GetValues<VolumeRunAxis>())
            {
                using var data = new BulkDataSession(64L << 20, 0);
                using var work = new WorkBuffers(data, Path.Combine(directory, axis.ToString()), preferResident: true);
                var volume = OrderedVolume(axis);
                var expected = VolumeGapRepair.Complete(volume, default);
                Check(expected.Count > volume.Samples.Count, "Test volume had no interpolated gaps");
                using var runs = VolumeRunBuilder.TryCreate(volume.Samples, default, work)
                    ?? throw new InvalidOperationException($"Did not detect runs along {axis}");
                var original = runs.ToDictionary();
                var serial = VolumeGapCandidates.Find(original, default, null, maximumWorkers: 1)!;
                var indexedGaps = VolumeGapCandidates.Find(runs, default, work, maximumWorkers: 8)!;
                Check(serial.Keys.SequenceEqual(indexedGaps.Keys), "Run skipping changed gap candidates or their order");

                var actual = VolumeGapRepair.Complete(volume, default, work, runs: runs);
                Check(runs.GapSources(default).SequenceEqual(actual.Keys), "Appended repairs were omitted from a later search");
                Check(actual.SequenceEqual(expected), "Indexed volume reordered or changed repairs");
                Check(actual.Keys.SequenceEqual(expected.Keys), "Cell traversal order changed");
                foreach (var pair in expected)
                {
                    var found = actual.TryGetValue(pair.Key, out var value);
                    Check(found && BitConverter.SingleToInt32Bits(value) == BitConverter.SingleToInt32Bits(pair.Value),
                        "A lookup lost a distance bit");
                }

                var reference = TetrahedralSurface.Extract(expected, 1, default);
                var indexed = TetrahedralSurface.Extract(actual, 1, default);
                Check(SimplificationGeometry.Vertices(reference).SequenceEqual(SimplificationGeometry.Vertices(indexed)),
                    "Run indexing changed interpolated vertices");
                Check(SimplificationGeometry.Faces(reference).SequenceEqual(SimplificationGeometry.Faces(indexed)),
                    "Run indexing changed triangle order or winding");
            }
        }));
        tests.Run("Volume run indexing respects budget, cancellation, duplicate detection and sparse bounds", () => InDirectory(directory =>
        {
            var volume = OrderedVolume(VolumeRunAxis.Z);
            var samples = volume.Samples;
            using var small = new BulkDataSession(65536, 0);
            using var limited = new WorkBuffers(small, Path.Combine(directory, "small"));
            Check(VolumeRunBuilder.TryCreate(samples, default, limited) == null, "Index exceeded the memory budget");
            using var data = new BulkDataSession(64L << 20, 0);
            using var work = new WorkBuffers(data, directory, preferResident: true);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var observed = false;
            try
            {
                using var index = VolumeRunBuilder.TryCreate(samples, cancelled.Token, work);
            }
            catch (OperationCanceledException)
            {
                observed = true;
            }

            Check(observed, "Volume indexing missed cancellation");
            var last = samples[^1];
            samples[^1] = last with
            {
                X = int.MaxValue
            };
            Check(VolumeRunBuilder.TryCreate(samples, default, work) == null, "Sparse bounds created an oversized directory");
            samples[^1] = samples[0];
            Check(VolumeRunBuilder.TryCreate(samples, default, work) == null, "Unordered input used the ordered index");
            samples[^1] = samples[^2];
            Check(VolumeRunBuilder.TryCreate(samples, default, work) == null, "Two samples were assigned to one position");
            var rejected = false;
            try
            {
                VolumeGapRepair.Complete(volume, default, work);
            }
            catch (ArgumentException)
            {
                rejected = true;
            }

            Check(rejected, "The fallback accepted a duplicate key");
        }));
        tests.Run("Sparse corner blocks handle negative coordinates, holes and eviction", () =>
        {
            var bricks = new SparseCornerBlocks(stackalloc Grid[SparseCornerBlocks.Capacity],
                stackalloc ulong[SparseCornerBlocks.Capacity],
                stackalloc float[SparseCornerBlocks.Capacity * SparseCornerBlocks.Sites]);
            var samples = new Dictionary<Grid, float>();
            for (var i = -130; i < 130; i++)
            {
                samples.Add(new Grid(i, -1, -1), i);
            }

            for (var i = 129; i >= -130; i--)
            {
                var site = new Grid(i, -1, -1);
                Check(bricks.Read(samples, site) == i && bricks.Read(samples, site) == i, "Wrong signed brick lookup");
                Check(float.IsNaN(bricks.Read(samples, new Grid(i, -2, -1))), "A missing corner was invented");
                Check(bricks.Read(samples, site.Add(64, 0, 0)) == i + 64 || i + 64 >= 130, "Aliased an evicted brick");
                Check(bricks.Read(samples, site) == i, "Eviction lost a corner");
            }
        });
        tests.Run("Parallel corner gathering preserves ordered welds across partial batches and missing samples", () =>
        {
            var samples = new Dictionary<Grid, float>();
            for (var index = 0; index < 27000; index++)
            {
                var x = index % 30;
                var y = index / 30 % 30;
                var z = index / 900;
                samples.Add(new Grid(x, y, z), z - 13 + (x % 3) * .25f);
            }

            samples.Remove(new Grid(11, 8, 13));
            samples[new Grid(7, 9, 12)] = float.NaN;
            var serial = TetrahedralSurface.Extract(new System.Collections.ObjectModel.ReadOnlyDictionary<Grid, float>(samples), .1, default);
            var indexed = new BinaryHashIndex<Grid, float>(samples.Count, new GridRecordCodec(), new FloatRecordCodec());
            foreach (var sample in samples)
            {
                indexed[sample.Key] = sample.Value;
            }

            var cached = TetrahedralSurface.Extract(indexed, .1, default);
            Check(SimplificationGeometry.Vertices(serial).SequenceEqual(SimplificationGeometry.Vertices(cached)), "Cached vertex mismatch");
            Check(SimplificationGeometry.Faces(serial).SequenceEqual(SimplificationGeometry.Faces(cached)), "Cached triangle mismatch");
            var parallel = TetrahedralSurface.Extract(samples, .1, default);
            Check(serial.Vertices.Count == parallel.Vertices.Count && serial.Faces.Count == parallel.Faces.Count,
                "Parallel corner gathering changed topology");
            for (var index = 0; index < serial.Vertices.Count; index++)
            {
                Check(serial.Vertices[index].SequenceEqual(parallel.Vertices[index]), "Changed a welded vertex");
            }

            for (var index = 0; index < serial.Faces.Count; index++)
            {
                Check(serial.Faces[index].SequenceEqual(parallel.Faces[index]), "Changed face order");
            }
        });
        tests.Run("Fragment cleanup retains exact geometry when resident tables spill and reports its own phase", () => InDirectory(directory =>
        {
            var source = new Surface();
            const int size = 65;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    source.Vertices.Add([x * .01, y * .01, 0]);
                    if (x > 0 && y > 0)
                    {
                        var vertex = y * size + x;
                        source.Faces.Add([vertex - size - 1, vertex - 1, vertex]);
                        source.Faces.Add([vertex - size - 1, vertex, vertex - size]);
                    }
                }
            }

            var isolated = source.Vertices.Count;
            source.Vertices.Add([0, 0, 1]);
            source.Vertices.Add([.001, 0, 1]);
            source.Vertices.Add([0, .001, 1]);
            source.Faces.Insert(17, [isolated, isolated + 1, isolated + 2]);
            var expected = SurfaceFragments.RemoveSmall(source, .1, default);
            Check(expected.Faces.Count == source.Faces.Count - 1 && expected.Vertices.Count == isolated,
                "Fragment cleanup must discard only the disconnected speck");
            foreach (var budget in new[] { 65536, 16 * 1024 * 1024 })
            {
                using var data = new BulkDataSession(budget, 0);
                using var work = new WorkBuffers(data, Path.Combine(directory, budget.ToString()));
                var paged = work.Surface();
                foreach (var vertex in source.Vertices)
                {
                    paged.Vertices.Add(vertex);
                }

                foreach (var face in source.Faces)
                {
                    paged.Faces.Add(face);
                }

                var before = data.Statistics;
                var updates = new List<OperationProgress>();
                var actual = SurfaceFragments.RemoveSmall(paged, .1, default, work, updates.Add);
                var after = data.Statistics;
                Check(actual.Vertices.Count == expected.Vertices.Count && actual.Faces.Count == expected.Faces.Count,
                    "Spilling fragment tables changed geometry counts");
                Check(actual.Vertices.Zip(expected.Vertices).All(pair => pair.First.SequenceEqual(pair.Second))
                    && actual.Faces.Zip(expected.Faces).All(pair => pair.First.SequenceEqual(pair.Second)),
                    "Spilling fragment tables changed ordered geometry");
                Check(updates.All(update => update.Operation == "Fragment cleanup")
                    && updates[^1].Completed == source.Faces.Count * 3L, "Fragment cleanup has no distinct completed progress phase");
                Check(after.PeakResidentBytes <= budget, "Fragment tables exceeded the shared memory budget");
                if (budget > 65536)
                {
                    var accesses = after.Hits + after.Misses - before.Hits - before.Misses;
                    Check(accesses < source.Faces.Count * 5L, "Component links still use per-record page-cache accesses");
                }
            }
        }));
        tests.Run("Parallel volume gap search preserves candidate order, batch tails and the bounded fallback", () => InDirectory(directory =>
        {
            var samples = new Dictionary<Grid, float>();
            for (var index = 0; index < 17003; index++)
            {
                samples.Add(new Grid(index * 16, 0, 0), 0);
                samples.Add(new Grid(index * 16 + 8, 0, 0), 0);
            }

            var serial = VolumeGapCandidates.Find(samples, default, null, maximumWorkers: 1)!;
            var parallel = VolumeGapCandidates.Find(samples, default, null, maximumWorkers: 4)!;
            Check(serial.Count == (samples.Count - 1) * 7, "Gap search omitted bracketed positions");
            Check(parallel.Keys.SequenceEqual(serial.Keys), "Parallel search changed candidate order or missed a batch tail");
            var limited = samples.Take(8193).ToDictionary();
            const int budget = 2 * 1024 * 1024;
            using var data = new BulkDataSession(budget, 0);
            using var work = new WorkBuffers(data, directory, preferResident: true);
            var fallback = VolumeGapCandidates.Find(limited, default, work, maximumWorkers: 4)!;
            Check(fallback.Keys.SequenceEqual(serial.Keys.Take((limited.Count - 1) * 7)), "The budget-limited search changed candidates");
            Check(data.Statistics.PeakResidentBytes <= budget, "Gap search exceeded the shared memory budget");

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var observedCancellation = false;
            try
            {
                VolumeGapCandidates.Find(samples, cancelled.Token, work, maximumWorkers: 4);
            }
            catch (OperationCanceledException)
            {
                observedCancellation = true;
            }

            Check(observedCancellation, "Gap search ignored cancellation");
        }));
        tests.Run("Volume interpolation covers a partial batch without using newly filled gaps", () =>
        {
            var volume = new FusedVolume { VoxelSize = 1 };
            const int side = 261;
            for (var y = 0; y < side; y++)
            {
                for (var x = 0; x < side; x++)
                {
                    if (x % 2 == 0 || y % 2 == 0)
                    {
                        volume.Samples.Add(new VolumeSample { X = x, Y = y, Distance = (x - y) * .125f });
                    }
                }
            }

            var completed = VolumeGapRepair.Complete(volume, default);
            Check(completed.Count == side * side, "A bounded planar gap was missed");
            for (var y = 1; y < side; y += 2)
            {
                for (var x = 1; x < side; x += 2)
                {
                    Check(completed[new Grid(x, y, 0)] == (x - y) * .125f, "Unexpected interpolated distance");
                }
            }
        });
        tests.Run("Resident extraction indexes preserve ordered geometry when they spill", () => InDirectory(directory =>
        {
            var volume = new FusedVolume { VoxelSize = 1 };
            for (var z = -8; z <= 8; z++)
            {
                for (var y = -8; y <= 8; y++)
                {
                    for (var x = -8; x <= 8; x++)
                    {
                        if (x == 0 && y == 0)
                        {
                            continue;
                        }

                        volume.Samples.Add(new VolumeSample
                        {
                            X = x,
                            Y = y,
                            Z = z,
                            Distance = (float)(Math.Sqrt(x * x + y * y + z * z) - 6)
                        });
                    }
                }
            }

            var expectedSamples = VolumeGapRepair.Complete(volume, default);
            var expected = new MeshBuilder().Extract(volume, default, backend: ComputeBackend.Cpu);
            foreach (var budget in new[] { 65536, 4 * 1024 * 1024 })
            {
                using var data = new BulkDataSession(budget, 0);
                using var work = new WorkBuffers(data, Path.Combine(directory, budget.ToString()));
                using (var scratch = work.CreateScope(preferResident: true))
                {
                    var samples = VolumeGapRepair.Complete(volume, default, scratch);
                    Check(samples.SequenceEqual(expectedSamples), "Resident gap repair changed ordered sample values");
                }

                var actual = new MeshBuilder().Extract(volume, default, work, backend: ComputeBackend.Cpu);
                Check(actual.Vertices.Count == expected.Vertices.Count && actual.Faces.Count == expected.Faces.Count,
                    "Resident extraction changed geometry counts");
                for (var index = 0; index < actual.Vertices.Count; index++)
                {
                    Check(actual.Vertices[index].SequenceEqual(expected.Vertices[index]), "Resident extraction changed a vertex or its order");
                }

                for (var index = 0; index < actual.Faces.Count; index++)
                {
                    Check(actual.Faces[index].SequenceEqual(expected.Faces[index]), "Resident extraction changed a triangle or its order");
                }

                Check(data.Statistics.PeakResidentBytes <= budget, "Extraction indexes exceeded the shared memory budget");
            }
        }));
        tests.Run("Resident mesh depths preserve excluded samples and fall back within the shared budget", () => InDirectory(directory =>
        {
            foreach (var budget in new[] { 65536, 4 * 1024 * 1024 })
            {
                using var data = new BulkDataSession(budget, 0);
                using var work = new WorkBuffers(data, Path.Combine(directory, budget.ToString()));
                var fixture = new FusionFixture();
                foreach (var map in fixture.Maps)
                {
                    var depths = work.List(new FloatRecordCodec());
                    for (var index = 0; index < map.Depth.Length; index++)
                    {
                        depths.Add(index % 31 == 0 ? 0 : map.Depth[index] + index % 7 * .01f);
                    }

                    map.Samples = new PagedDepthSamples((IReadOnlyList<float>)depths, []);
                    map.Depth = [];
                }

                fixture.Project.Settings.ExclusionRegions.Add(new ExclusionRegion { Width = 1, Height = 1, Depth = 1 });
                using var expected = new MeshDepthContext(fixture.Project, fixture.Scene, fixture.Maps);
                using (var actual = new MeshDepthContext(fixture.Project, fixture.Scene, fixture.Maps, work))
                {
                    Check(actual.Views.All(view => (view.Map.Samples is MeshDepthSamples) == (budget > 65536)),
                        "Resident depth preparation did not respect the available budget");
                    for (var view = 0; view < actual.Views.Length; view++)
                    {
                        var before = expected.Views[view];
                        var after = actual.Views[view];
                        var copy = new float[before.Map.SampleCount];
                        after.Map.ReadDepth(0, copy);
                        for (var index = 0; index < copy.Length; index++)
                        {
                            Check(BitConverter.SingleToInt32Bits(copy[index]) == BitConverter.SingleToInt32Bits(before.Map.DepthAt(index)),
                                "Snapshot changed a depth sample or exclusion");
                            Check(after.Map.ConfidenceAt(index) == before.Map.ConfidenceAt(index), "Snapshot lost confidence");
                        }

                        Parallel.For(0, 512, query =>
                        {
                            var point = new V3((query % 31 - 15) * .1, (query % 23 - 11) * .1, 10);
                            Check(before.Difference(point).Equals(after.Difference(point)), "Resident depth changed a difference query");
                            Check(before.Observe(point, .01).Equals(after.Observe(point, .01)), "Resident depth changed visibility evidence");
                            var expectedSurface = before.TrySurfacePoint(point, .01, out var first);
                            var actualSurface = after.TrySurfacePoint(point, .01, out var second);
                            Check(expectedSurface == actualSurface && first == second, "Resident depth changed a surface query");
                        });
                    }

                    Check(data.Statistics.PeakResidentBytes <= budget, "Depth snapshots escaped the shared memory budget");
                }

                if (budget > 65536)
                {
                    using var released = work.TryReserveMemory(budget / 4 * 3);
                    Check(released != null, "Disposing prepared depths did not release the reservation");
                }
            }
        }));
        tests.Run("Triangle indexes account for all buffers and spill without changing queries", () => InDirectory(directory =>
        {
            var mesh = new Surface();
            const int side = 40;
            for (var y = 0; y <= side; y++)
            {
                for (var x = 0; x <= side; x++)
                {
                    mesh.Vertices.Add([x * .1, y * .1, Math.Sin(x * .1) * .03]);
                }
            }

            for (var y = 0; y < side; y++)
            {
                for (var x = 0; x < side; x++)
                {
                    var a = y * (side + 1) + x;
                    mesh.Faces.Add([a, a + 1, a + side + 2]);
                    mesh.Faces.Add([a, a + side + 2, a + side + 1]);
                }
            }

            using var expected = new SurfaceTriangleIndex(mesh, default);
            foreach (var budget in new[] { 65536, 4 * 1024 * 1024 })
            {
                using var data = new BulkDataSession(budget, 0);
                using var work = new WorkBuffers(data, Path.Combine(directory, budget.ToString()));
                var paged = work.Surface();
                foreach (var vertex in mesh.Vertices)
                {
                    paged.Vertices.Add(vertex);
                }

                foreach (var face in mesh.Faces)
                {
                    paged.Faces.Add(face);
                }

                var before = data.Statistics.ScratchBytes;
                using (var actual = new SurfaceTriangleIndex(paged, default, work))
                {
                    var random = new Random(716);
                    for (var query = 0; query < 100; query++)
                    {
                        var point = new V3(random.NextDouble() * 4, random.NextDouble() * 4, .5);
                        Check(actual.Nearest(point, 2) == expected.Nearest(point, 2), "Paging changed nearest surface queries");
                        Check(actual.HasOccluder(point, point - new V3(0, 0, 1)) == expected.HasOccluder(point, point - new V3(0, 0, 1)),
                            "Paging changed occlusion");
                    }

                    Check(data.Statistics.PeakResidentBytes <= budget, "Index arrays escaped the shared budget");
                }

                Check(data.Statistics.ScratchBytes == before, "Index disposal retained temporary records");
            }
        }));
        tests.Run("Prepared mesh views are reused only within their owning inputs", () =>
        {
            var fixture = new FusionFixture();
            fixture.Project.Settings.ExclusionRegions.Add(new ExclusionRegion { Width = 1, Height = 1, Depth = 1 });
            var prepared = new MeshDepthContext(fixture.Project, fixture.Scene, fixture.Maps);
            Check(prepared.Views.Length == fixture.Maps.Count && !ReferenceEquals(prepared.Views[0].Map, fixture.Maps[0]),
                "Exclusion-aware views were not prepared");
            var first = prepared.Views[0];
            Check(ReferenceEquals(first, prepared.Views[0]), "Prepared views were reconstructed on access");
            fixture.Project.Settings.ExclusionRegions.Clear();
            var next = new MeshDepthContext(fixture.Project, fixture.Scene, fixture.Maps);
            Check(ReferenceEquals(next.Views[0].Map, fixture.Maps[0]) && !ReferenceEquals(next.Views[0], first),
                "A later run retained stale excluded depths");
        });
        tests.Run("Volume prefetch preserves CPU fallback ordering and explicit Metal failures", () =>
        {
            var keys = Enumerable.Range(0, VolumeCellBatch.Capacity * 2 + 17).Select(index => new Grid(index, -index, 7)).ToArray();
            using var session = new FailingVolumeComputeSession();
            using (var reader = new VolumeCellReader(keys, session, ComputeBackend.Auto, 0, default))
            {
                var seen = 0;
                while (reader.Read() is { } batch)
                {
                    Check(!batch.Accelerated, "Failed GPU batch remained accelerated");
                    for (var index = 0; index < batch.Count; index++)
                    {
                        Check(batch.Keys[index] == keys[seen++], "Fallback reordered or skipped a batch");
                    }
                }

                Check(seen == keys.Length && session.Attempts == 1, "Fallback lost its tail or retried a failed session");
            }

            using (var reader = new VolumeCellReader(keys, session, ComputeBackend.Metal, 0, default))
            {
                try
                {
                    reader.Read();
                    throw new InvalidOperationException("Required Metal failure was swallowed");
                }
                catch (ComputeException)
                {
                }
            }

            using var cancellation = new CancellationTokenSource();
            using var cancelled = new VolumeCellReader(keys, null, ComputeBackend.Cpu, 0, cancellation.Token);
            cancelled.Read();
            cancellation.Cancel();
            try
            {
                cancelled.Read();
                throw new InvalidOperationException("Prefetch ignored cancellation");
            }
            catch (OperationCanceledException)
            {
            }
        });
        tests.Run("Graph cut preserves reverse capacity, disconnected ties and the final reachable set", () =>
        {
            var cut = new BinaryCut(3);
            cut.Unary(0, 1, 0);
            cut.Unary(1, 0, 3);
            cut.Unary(2, 0, 0);
            cut.Pair(0, 1, 0, 2);
            cut.Pair(1, 2, 0, 0);
            var expansion = new bool[3];
            cut.Solve(expansion, default);
            Check(expansion.SequenceEqual([false, false, true]), "Unexpected minimum cut or tie resolution");
        });
        tests.Run("Batched refit matches serial geometry through the final partial batch", () => InDirectory(directory =>
        {
            var source = ThinSurfaceFixture.Create(91);
            var observed = ThinSurfaceFixture.Create(91);
            foreach (var point in observed.Vertices)
            {
                point[2] += .001;
            }

            using var data = new BulkDataSession(256L << 20, 0);
            using var work = new WorkBuffers(data, directory, preferResident: true);
            var refitter = new SurfaceDetailRefitter();
            var serial = refitter.Refit(source, observed, .01, default);
            var batched = refitter.Refit(source, observed, .01, default, work);
            Check(!SimplificationGeometry.Vertices(source).SequenceEqual(SimplificationGeometry.Vertices(serial)),
                "The fixture did not move any vertices");
            Check(SimplificationGeometry.Vertices(serial).SequenceEqual(SimplificationGeometry.Vertices(batched)),
                "Refit changed a vertex");
            Check(SimplificationGeometry.Faces(serial).SequenceEqual(SimplificationGeometry.Faces(batched)),
                "Refit changed face order or winding");
        }));
        tests.Run("Photograph selection agrees across reserved and spilled graph storage", () => InDirectory(directory =>
        {
            const int count = 601;
            var candidates = new FaceViewCandidateStore(count, null, default);
            var neighbours = Enumerable.Repeat(-1, count * 3).ToArray();
            var penalties = Enumerable.Repeat(.375, count * 3).ToArray();
            var initial = new int[count];
            for (var face = 0; face < count; face++)
            {
                initial[face] = face % 3;
                candidates.Set(face, [new FaceViewCandidate(0, .25, 1),
                    new FaceViewCandidate(1, face % 7 == 0 ? 0 : .5, 1), new FaceViewCandidate(2, .75, 1)]);
                neighbours[face * 3] = face - 1;
                neighbours[face * 3 + 1] = face + 1 == count ? -1 : face + 1;
            }

            foreach (var budget in new[] { 65536, 8 << 20 })
            {
                using var session = artifacts.OpenSession(budget, 0);
                using var work = new WorkBuffers(session, Path.Combine(directory, budget.ToString()), preferResident: true);
                var labels = (int[])initial.Clone();
                FaceViewOptimizer.Optimize(candidates, labels, neighbours, penalties, 3, default, work: work);
                Check(labels.All(view => view == 0), "Unexpected photograph assignment.");
                Check(session.Statistics.ResidentBytes <= budget, "Photograph graph exceeded the page budget.");
                Check((session.Statistics.WrittenBytes > 0) == (budget == 65536), "Unexpected graph storage path.");
            }
        }));
        tests.Run("Graph cut storage spills within budget without changing reused solves", () => InDirectory(directory =>
        {
            using var session = artifacts.OpenSession(65536, 0);
            using var work = new WorkBuffers(session, directory, preferResident: true);
            var actual = new BinaryCut(601, work);
            var expected = new BinaryCut(601);
            var random = new Random(32);
            foreach (var count in new[] { 601, 107, 499 })
            {
                actual.Reset(count);
                expected.Reset(count);
                for (var node = 0; node < count; node++)
                {
                    var keep = random.NextDouble();
                    var change = random.NextDouble();
                    actual.Unary(node, keep, change);
                    expected.Unary(node, keep, change);
                    if (node > 0)
                    {
                        actual.Pair(node - 1, node, .3, .3);
                        expected.Pair(node - 1, node, .3, .3);
                    }
                }

                var labels = work.Filled(count + 13, false, new BoolRecordCodec());
                var reference = new bool[count];
                actual.Solve(labels, default);
                expected.Solve(reference, default);
                Check(labels.Take(count).SequenceEqual(reference), "Spilled graph changed an expansion");
                Check(session.Statistics.ResidentBytes <= 65536, "Graph exceeded the shared budget");
            }

            Check(session.Statistics.WrittenBytes > 0, "Graph fixture did not exercise spilling");
        }));
        tests.Run("Packed vertex accumulation preserves all ten scalar coefficients", () =>
        {
            var vertex = new Vertex();
            var expected = new double[10];
            var random = new Random(179);
            for (var plane = 0; plane < 127; plane++)
            {
                var contribution = new Quadric();
                for (var index = 0; index < expected.Length; index++)
                {
                    contribution[index] = (random.NextDouble() - .5) * Math.ScaleB(1, plane % 23);
                    expected[index] += contribution[index];
                }

                vertex.Accumulate(contribution);
            }

            ReadOnlySpan<int> coefficients = [0, 1, 2, 3, 5, 6, 7, 10, 11, 15];
            for (var index = 0; index < expected.Length; index++)
            {
                var actual = vertex[coefficients[index]];
                Check(BitConverter.DoubleToInt64Bits(actual) == BitConverter.DoubleToInt64Bits(expected[index]),
                    "Vertex accumulation changed the scalar sum.");
            }
        });
        tests.Run("Paired SIMD quadrics preserve scalar accumulation bits", () =>
        {
            var random = new Random(731);
            var points = new V3[3];
            var errors = new double[3];
            for (var iteration = 0; iteration < 4096; iteration++)
            {
                var first = new Vertex();
                var second = new Vertex();
                var scale = Math.Pow(10, iteration % 51 - 25);
                for (var row = 0; row < 4; row++)
                {
                    for (var column = row; column < 4; column++)
                    {
                        first[row * 4 + column] = (random.NextDouble() - .5) * scale;
                        second[row * 4 + column] = (random.NextDouble() - .5) * scale;
                    }
                }

                for (var point = 0; point < points.Length; point++)
                {
                    points[point] = new V3(random.NextDouble() - .5, random.NextDouble() - .5, random.NextDouble() - .5);
                }

                if (iteration % 7 == 0)
                {
                    points[0] = new V3(-0d, double.Epsilon, 0);
                }

                new EdgeQuadric(first, second).Evaluate(points, errors);
                for (var point = 0; point < points.Length; point++)
                {
                    double[] values = [points[point].X, points[point].Y, points[point].Z, 1];
                    var expected = 0d;
                    for (var row = 0; row < 4; row++)
                    {
                        for (var column = 0; column < 4; column++)
                        {
                            expected += values[row] * values[column] * (first[row * 4 + column] + second[row * 4 + column]);
                        }
                    }

                    Check(BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(errors[point]), "SIMD changed a collapse error");
                }
            }
        });
        tests.Run("Partial candidate ranking matches a complete stable camera ranking", () =>
        {
            var random = new Random(17);
            for (var count = 0; count < 1500; count += 7)
            {
                var candidates = Enumerable.Range(0, count).Select(view => new FaceViewCandidate(view, random.Next(8), 1)).ToList();
                random.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(candidates));
                var expected = candidates.OrderByDescending(candidate => candidate.Cost).ThenBy(candidate => candidate.View).Take(32).ToArray();
                FaceViewCandidateRanking.RetainBest(candidates, 32);
                Check(candidates.SequenceEqual(expected), "Partial ranking changed selected cameras");
            }
        });
        tests.Run("Camera box rejection retains visible borders and large world coordinates", () =>
        {
            var photo = new Photo { Width = 800, Height = 600, FocalPixels = 400 };
            var random = new Random(912);
            foreach (var origin in new[] { 0d, 1e10, -1e10 })
            {
                var angle = .39;
                double[] rotation = [Math.Cos(angle), 0, Math.Sin(angle), 0, 1, 0, -Math.Sin(angle), 0, Math.Cos(angle)];
                var camera = new CameraPose { Centre = [origin, -origin, origin], Rotation = rotation };
                var projection = new CameraProjector(photo, camera);
                for (var iteration = 0; iteration < 10000; iteration++)
                {
                    var depth = .1 + random.NextDouble() * 100;
                    var x = iteration % 3 == 0 ? 1d : 1 + random.NextDouble() * 798;
                    var y = iteration % 5 == 0 ? 1d : 1 + random.NextDouble() * 598;
                    var local = new V3((x - 400) * depth / 400, (y - 300) * depth / 400, depth);
                    var world = CameraGeometry.Rotate(rotation, local) + new V3(camera.Centre);
                    var pixel = projection.Project(world);
                    if (pixel.HasValue && pixel.Value.X >= 1 && pixel.Value.X < 799 && pixel.Value.Y >= 1 && pixel.Value.Y < 599)
                    {
                        Check(projection.MaySee(world, world), "Rejected an exactly visible point");
                    }
                }

                var behind = CameraGeometry.Rotate(rotation, new V3(0, 0, -10)) + new V3(camera.Centre);
                Check(!projection.MaySee(behind, behind), "Behind-camera rejection is ineffective");
            }
        });
        tests.Run("Incremental triangle bounds match exhaustive intersections on paged and resident storage", () => InDirectory(directory =>
        {
            using var session = artifacts.OpenSession(65536, 0);
            using var work = new WorkBuffers(session, directory);
            var index = new DynamicTriangleIndex(work);
            var triangles = new List<SurfaceTriangle>();
            var random = new Random(91);
            V3 Point() => new(random.NextDouble() * 10, random.NextDouble() * 10, random.NextDouble() * 10);
            for (var step = 0; step < 500; step++)
            {
                var centre = new V3(step * .05, step % 5, 0);
                var triangle = new SurfaceTriangle(centre, centre + new V3(.5, 0, .3), centre + new V3(0, .5, -.3));
                index.Add(triangle);
                triangles.Add(triangle);
                for (var query = 0; query < 3; query++)
                {
                    var test = new SurfaceTriangle(Point(), Point(), Point());
                    Check(index.Intersects(test) == triangles.Any(other => SurfaceTriangleIntersection.Intersects(test, other)), "Incremental bounds missed an intersection");
                }
            }
        }));
        tests.Run("Contiguous adjacency initialization retains mutation and encounter order", () => InDirectory(directory =>
        {
            using var session = artifacts.OpenSession(65536, 0);
            using var work = new WorkBuffers(session, directory);
            var faces = new List<FaceVertices>();
            var random = new Random(31);
            for (var face = 0; face < 1000; face++)
            {
                faces.Add(new FaceVertices(random.Next(100), random.Next(100), random.Next(100)));
            }

            var expected = new VertexFacesStore(100, null);
            var actual = new VertexFacesStore(100, work);
            for (var face = 0; face < faces.Count; face++)
            {
                for (var corner = 0; corner < 3; corner++)
                {
                    expected.Add(faces[face][corner], face);
                }
            }

            actual.Initialize(faces, default);
            for (var mutation = 0; mutation < 3000; mutation++)
            {
                var vertex = random.Next(100);
                var face = random.Next(1000);
                if (mutation % 2 == 0)
                {
                    Check(actual.Remove(vertex, face) == expected.Remove(vertex, face), "Adjacency removal changed");
                }
                else
                {
                    actual.Add(vertex, face);
                    expected.Add(vertex, face);
                }

                Check(actual.Faces(vertex).ToArray().SequenceEqual(expected.Faces(vertex).ToArray()), "Adjacency order changed");
            }
        }));
        tests.Run("New paging files avoid zero reads and retain dirty cross-page writes", () => InDirectory(directory =>
        {
            using var session = artifacts.OpenSession(65536, 0);
            var records = session.Open(Path.Combine(directory, "values.bin"), new IntRecordCodec(), true);
            var expected = Enumerable.Range(0, 100003).ToArray();
            records.AddRange(expected);
            Check(session.Statistics.ReadBytes == 0, "New pages read zero-filled disk space");
            var changed = Enumerable.Repeat(-19, 9000).ToArray();
            records.WriteRange(16000, changed);
            changed.CopyTo(expected, 16000);
            var actual = new int[expected.Length];
            records.ReadRange(0, actual);
            Check(actual.SequenceEqual(expected), "Dirty range or eviction lost records");
            records.Commit();
            var written = session.Statistics.WrittenBytes;
            records.Commit();
            Check(session.Statistics.WrittenBytes == written, "Repeated commit rewrote unchanged headers");
        }));
        tests.Run("Bulk publication preserves payload bytes and write-time checksums", () => InDirectory(directory =>
        {
            using var session = artifacts.OpenSession(65536, 0);
            using var work = new WorkBuffers(session, Path.Combine(directory, "scratch"));
            var mesh = work.Surface();
            for (var index = 0; index < 6007; index++)
            {
                mesh.Vertices.Add([index * Math.PI, -0d, double.Epsilon]);
                mesh.Faces.Add([index, index, index]);
                mesh.SourceImages.Add(index % 2 == 0 ? "second" : "first");
            }

            mesh.Vertices[3] = [-19, 17, 99];
            using var scope = writes.BeginScope();
            var path = Path.Combine(directory, "mesh.json");
            artifacts.Write(path, mesh);
            using var saved = artifacts.OpenSession(65536, 0);
            var actual = saved.Read<Surface>(path);
            for (var index = 0; index < mesh.Vertices.Count; index++)
            {
                Check(actual.Vertices[index].SequenceEqual(mesh.Vertices[index]) && actual.Faces[index].SequenceEqual(mesh.Faces[index]), "Bulk copy changed geometry");
                Check(actual.SourceImages[index] == mesh.SourceImages[index], "Bulk copy reused a different string table");
            }

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                Check(scope.TryGetChecksum(file, out var checksum), "Published artifact lacks a write-time checksum");
                Check(checksum == Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))), "Write-time checksum is incorrect");
            }

            using (var nested = writes.BeginScope())
            {
                var other = Path.Combine(directory, "nested.json");
                artifacts.Write(other, new Surface());
                Check(nested.TryGetChecksum(other, out _) && !scope.TryGetChecksum(other, out _), "Checksum scopes leaked");
            }

            File.AppendAllText(path, " ");
            Check(!scope.TryGetChecksum(path, out _), "Modified file retained a stale checksum");
        }));
        tests.Run("Restoration geometry agrees for paged and resident surfaces", () => InDirectory(directory =>
        {
            using var data = new BulkDataSession(65536, 0);
            using var work = new WorkBuffers(data, directory);
            var resident = new Surface
            {
                Vertices = [[1000000, 0, 2], [1000002, 0, 2], [1000000, 2, 2]],
                Faces = [[0, 1, 2]]
            };
            var paged = work.Surface();
            foreach (var vertex in resident.Vertices)
            {
                paged.Vertices.Add(vertex);
            }

            paged.Faces.Add(resident.Faces[0]);
            var texture = new TextureResult { Size = 32, Uvs = [[0, 0], [1, 0], [0, 1]] };
            var expected = new Echo.Texturing.Rasterization.RestorationTriangle(new SurfaceGeometryReader(resident), texture, 0);
            var actual = new Echo.Texturing.Rasterization.RestorationTriangle(new SurfaceGeometryReader(paged), texture, 0);
            Check(actual.Normal == expected.Normal && actual.Left == expected.Left && actual.Right == expected.Right,
                "Paged restoration changed its normal or horizontal bounds");
            Check(actual.Top == expected.Top && actual.Bottom == expected.Bottom, "Paged restoration changed vertical bounds");
            for (var y = -1; y <= 32; y++)
            {
                for (var x = -1; x <= 32; x++)
                {
                    var expectedHit = expected.TryPoint(x + .5, y + .5, out var expectedPoint);
                    var actualHit = actual.TryPoint(x + .5, y + .5, out var actualPoint);
                    Check(actualHit == expectedHit && actualPoint == expectedPoint, "Paged restoration changed a projected point");
                }
            }
        }));
        tests.Run("Incremental ear clipping preserves the original triangulation order", () =>
        {
            var random = new Random(51);
            // Descending sizes also exercise reused pool buckets with unused tails.
            foreach (var count in Enumerable.Range(0, 42).Select(index => 4 + index * 3).Concat(Enumerable.Range(0, 42).Select(index => 127 - index * 3)))
            {
                var points = new V3[count];
                for (var index = 0; index < count; index++)
                {
                    var radius = 1 + random.NextDouble();
                    var angle = index * 2 * Math.PI / count;
                    points[index] = new V3(radius * Math.Cos(angle), radius * Math.Sin(angle), 0);
                }

                var boundary = Enumerable.Range(0, count).ToList();
                var edges = new BinaryHashIndex<SurfaceEdge, RepairEdge>(count, new SurfaceEdgeRecordCodec(), new RepairEdgeRecordCodec());
                var actual = PlanarEarTriangulation.Fill(boundary, points, new V3(0, 0, 1), edges, default);
                var expected = ReferenceEars(points);
                Check(actual != null && actual.Count == expected.Count, "Ear count changed");
                Check(actual!.SelectMany(face => face).SequenceEqual(expected.SelectMany(face => face)), "Ear encounter order changed");
            }
        });
    }

    private void VerifyWeldLifetime()
    {
        var origin = new Grid(-1, 4, 7);
        var point = new VolumeEdge(origin, 0);
        var x = TetrahedralSurface.EdgeBetween(origin, origin.Add(1, 0, 0));
        var y = TetrahedralSurface.EdgeBetween(origin, origin.Add(0, 1, 0));
        var z = TetrahedralSurface.EdgeBetween(origin, origin.Add(0, 0, 1));
        var diagonal = TetrahedralSurface.EdgeBetween(origin, origin.Add(1, 1, 0));
        // Force every edge into one slot. The diagonal must find its first
        // owner after the replacement has already used all four visits.
        foreach (var capacity in new[] { 0, 1, 64 })
        {
            var welds = new VolumeWeldIndex(32, capacity, null, default);
            var expected = new Dictionary<VolumeEdge, int>();
            VolumeEdge[] visits = [point, diagonal, x, x, point, x, x, diagonal, y, point, z, z, z, z, point, y, point, point];
            for (var i = 0; i < visits.Length; i++)
            {
                var edge = visits[i];
                var added = welds.TryAdd(edge, i, out var existing);
                Check(added == expected.TryAdd(edge, i), "Lost an existing crossing or reused a different edge");
                Check(added || existing == expected[edge], "Wrong owner after eviction");
            }
        }
    }

    private void VerifyAdaptiveCells()
    {
        var samples = new Dictionary<Grid, float>();
        for (var axis = 0; axis < 3; axis++)
        {
            foreach (var sign in new[] { -1, 1 })
            {
                for (var index = 0; index < 8; index++)
                {
                    var point = new Grid(index & 1, (index >> 1) & 1, index >> 2);
                    samples[point] = sign * (((index >> axis) & 1) - .25f);
                }

                var mesh = TetrahedralSurface.Extract(samples, 1, default);
                Check(mesh.Vertices.Count == 4 && mesh.Faces.Count == 2, "A planar patch needs only the four axis crossings");
                foreach (var face in mesh.Faces)
                {
                    var a = new V3(mesh.Vertices[face[0]]);
                    var b = new V3(mesh.Vertices[face[1]]);
                    var c = new V3(mesh.Vertices[face[2]]);
                    Check((b - a).Cross(c - a).Array[axis] == sign, "The reduced quad must point towards positive distance");
                }
            }
        }

        samples[new Grid(1, 1, 0)] = -8;
        var bent = TetrahedralSurface.Extract(samples, 1, default);
        Check(bent.Faces.Count > 2 && bent.Vertices.Any(v => v[2] > .9), "A steep corner must survive adaptive extraction");
    }

    private void VerifyReducedFans()
    {
        var values = new Dictionary<Grid, float>();
        for (var axis = -1; axis < 3; axis++)
        {
            foreach (var reverse in new[] { false, true })
            {
                foreach (var sign in new[] { -1, 1 })
                {
                    var normal = new V3(axis == 0 ? .125 : 1, axis == 1 ? .125 : 1, axis == 2 ? .125 : 1);
                    for (var index = 0; index < 8; index++)
                    {
                        var point = new Grid(index & 1, (index >> 1) & 1, index >> 2);
                        var offset = new V3(point.X, point.Y, point.Z);
                        var local = reverse ? new V3(1, 1, 1) - offset : offset;
                        values[point] = sign * (float)(local.Dot(normal) - .625);
                    }

                    var mesh = TetrahedralSurface.Extract(values, 1, default);
                    var expected = axis < 0 ? 1 : 2;
                    Check(mesh.Faces.Count == expected && mesh.Vertices.Count == expected + 2, "Redundant body crossing");
                    foreach (var face in mesh.Faces)
                    {
                        var a = new V3(mesh.Vertices[face[0]]);
                        var b = new V3(mesh.Vertices[face[1]]);
                        var c = new V3(mesh.Vertices[face[2]]);
                        var orientation = (b - a).Cross(c - a).Dot(normal);
                        Check(orientation * sign * (reverse ? -1 : 1) > 0, "Folded or reversed corner cut");
                    }

                    if (axis < 0)
                    {
                        // Changing only the opposite corner leaves all three
                        // shortened boundary edges untouched but moves the centre.
                        values[reverse ? new Grid(0, 0, 0) : new Grid(1, 1, 1)] = sign * .125f;
                        var bent = TetrahedralSurface.Extract(values, 1, default);
                        Check(bent.Faces.Count == 3, "An interior bend must survive straight boundary edges");
                    }
                }
            }
        }
    }

    private void VerifyAdaptiveWelds()
    {
        // Surround each possible sign pattern with positive samples. Different
        // magnitudes exercise straight, bent and partially reduced cell faces.
        var samples = new Dictionary<Grid, float>();
        for (var i = 0; i < 64; i++)
        {
            samples.Add(new Grid(i & 3, (i >> 2) & 3, i >> 4), 1);
        }

        for (var mask = 1; mask < 256; mask++)
        {
            for (var i = 0; i < 8; i++)
            {
                var point = new Grid(1 + (i & 1), 1 + ((i >> 1) & 1), 1 + (i >> 2));
                var magnitude = i % 3 == 0 ? .0625f : 1f;
                samples[point] = (mask & (1 << i)) == 0 ? magnitude : -magnitude;
            }

            var mesh = TetrahedralSurface.Extract(samples, 1, default);
            var edges = new HashSet<SurfaceEdge>();
            foreach (var face in mesh.Faces)
            {
                for (var i = 0; i < 3; i++)
                {
                    var edge = new SurfaceEdge(face[i], face[(i + 1) % 3]);
                    Check(edges.Add(edge), $"Repeated directed edge for pattern {mask}");
                }
            }

            Check(edges.Count > 0 && edges.All(edge => edges.Contains(new SurfaceEdge(edge.B, edge.A))),
                $"Open seam or inconsistent winding for pattern {mask}");
        }
    }

    private List<int[]> ReferenceEars(V3[] points)
    {
        var remaining = Enumerable.Range(0, points.Length).ToList();
        var result = new List<int[]>();
        var normal = new V3(0, 0, 1);
        while (remaining.Count > 3)
        {
            var found = false;
            for (var index = 0; index < remaining.Count; index++)
            {
                var before = remaining[(index + remaining.Count - 1) % remaining.Count];
                var current = remaining[index];
                var after = remaining[(index + 1) % remaining.Count];
                var a = points[before];
                var b = points[current];
                var c = points[after];
                if ((b - a).Cross(c - a).Dot(normal) <= 1e-12)
                {
                    continue;
                }

                var blocked = remaining.Any(vertex => vertex != before && vertex != current && vertex != after
                    && (b - a).Cross(points[vertex] - a).Dot(normal) >= -1e-12
                    && (c - b).Cross(points[vertex] - b).Dot(normal) >= -1e-12
                    && (a - c).Cross(points[vertex] - c).Dot(normal) >= -1e-12);
                if (blocked)
                {
                    continue;
                }

                result.Add([before, current, after]);
                remaining.RemoveAt(index);
                found = true;
                break;
            }

            Check(found, "Invalid reference polygon");
        }

        result.Add(remaining.ToArray());
        return result;
    }

    private FusedVolume OrderedVolume(VolumeRunAxis axis)
    {
        var volume = new FusedVolume { VoxelSize = 1 };
        for (var x = -14; x <= 14; x++)
        {
            for (var y = -14; y <= 14; y++)
            {
                for (var z = -16; z <= 16; z++)
                {
                    // The first column is a singleton. The first two samples
                    // alone do not identify the direction of the longer runs.
                    var singleton = x == -14 && y == -14 && z != -16;
                    var hole = y % 4 == 0 && z % 5 == 0;
                    if (singleton || hole || x == -11)
                    {
                        continue;
                    }

                    var sample = axis switch
                    {
                        VolumeRunAxis.X => new VolumeSample { X = z, Y = x, Z = y },
                        VolumeRunAxis.Y => new VolumeSample { X = x, Y = z, Z = y },
                        _ => new VolumeSample { X = x, Y = y, Z = z }
                    };
                    sample.Distance = z == 0 ? -0.0f : z * .125f;
                    volume.Samples.Add(sample);
                }
            }
        }

        return volume;
    }

    private void InDirectory(Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-optimization-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            action(directory);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
