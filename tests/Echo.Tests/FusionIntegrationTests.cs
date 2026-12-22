using System.Runtime.CompilerServices;
using Echo.Compute;
using Echo.Fusion;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Storage.Records;
using Echo.Storage;

namespace Echo.Tests;

public sealed class FusionIntegrationTests
{
    private readonly IComputeService compute;

    public FusionIntegrationTests(IComputeService compute)
    {
        this.compute = compute;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("CPU fusion rejects a zero crossing supported only by distant interpolation tails",
            () => CheckLocalSupport(ComputeBackend.Cpu, 0));

        tests.Run("Column collisions, gaps and repeated rays preserve every fusion cell across batches", () =>
        {
            using var data = new BulkDataSession(16L << 20, 0);
            foreach (var axis in Enum.GetValues<GridAxis>())
            {
                using var records = data.TemporaryRecords(Path.GetTempPath(), new GridSpanRecordCodec(), preferResident: true);
                var runs = new FusionGridRuns(records, default);
                var batch = new FusionGridBatch(17, runs, axis);
                var expected = new HashSet<Grid>();
                var random = new Random(251);
                for (var i = 0; i < 2000; i++)
                {
                    var cell = new Grid(random.Next(-3, 4), random.Next(-3, 4), random.Next(-30, 31));
                    batch.Add(FusionGridAxes.ToWorld(cell, axis));
                    for (var z = cell.Z - 1; z <= cell.Z + 2; z++)
                    {
                        expected.Add(new Grid(cell.X, cell.Y, z));
                    }
                }

                batch.Flush();
                GridSpan? previous = null;
                foreach (var span in runs.Finish().Read())
                {
                    if (previous is { } last)
                    {
                        Check(last.CompareTo(span) < 0 && !last.Joins(span), "Unmerged or unordered fusion span");
                    }

                    for (var z = span.FirstZ; z <= span.LastZ; z++)
                    {
                        Check(expected.Remove(new Grid(span.X, span.Y, z)), "Unexpected or duplicate fusion cell");
                    }

                    previous = span;
                }

                Check(expected.Count == 0, "Missing fusion cells");
            }
        });
        tests.Run("Fusion overlaps integration with persistence and joins writers before releasing output buffers", () =>
        {
            using var firstSaving = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var saved = new System.Collections.Concurrent.ConcurrentDictionary<long, VolumeSample[]>();
            var store = new DelegateFusionChunkStore((first, count, build) =>
            {
                var samples = build();
                if (first == 0)
                {
                    firstSaving.Set();
                    if (!release.Wait(TimeSpan.FromSeconds(10)))
                    {
                        throw new TimeoutException("The test did not release the checkpoint writer");
                    }
                }

                saved[first] = samples.ToArray();
                return samples;
            });
            using var pipeline = new FusionChunkPipeline(store);
            try
            {
                var first = pipeline.ReadOrBuild(0, 1, () => new[] { new VolumeSample { X = 17 } }).Single();
                Check(firstSaving.Wait(TimeSpan.FromSeconds(5)), "The first checkpoint did not start saving");
                var second = pipeline.ReadOrBuild(1, 1, () => new[] { new VolumeSample { X = 23 } }).Single();
                Check(first.X == 17 && second.X == 23 && !saved.ContainsKey(0),
                    "The second integration must finish while the first checkpoint is still blocked");
            }
            finally
            {
                release.Set();
            }

            pipeline.Dispose();
            Check(saved.Count == 2 && saved[0][0].X == 17 && saved[1][0].X == 23, "Drain lost a checkpoint");
        });
        tests.Run("Fusion pipeline surfaces write failures and cancellation instead of publishing success", () =>
        {
            foreach (var cancelled in new[] { false, true })
            {
                var store = new DelegateFusionChunkStore((first, count, build) =>
                {
                    var samples = build();
                    if (cancelled)
                    {
                        throw new OperationCanceledException();
                    }

                    throw new IOException("checkpoint write failed");
                });
                var pipeline = new FusionChunkPipeline(store);
                pipeline.ReadOrBuild(0, 1, () => new[] { new VolumeSample { X = 17 } });
                try
                {
                    pipeline.Dispose();
                    throw new InvalidOperationException("Expected checkpoint failure");
                }
                catch (OperationCanceledException) when (cancelled)
                {
                }
                catch (IOException) when (!cancelled)
                {
                }
            }
        });
        tests.Run("Overlapping fusion chunks keep the preceding integration buffer unchanged", () =>
        {
            var fixture = Fixture();
            var grid = new FusionCandidateGrid([new GridSpan(0, 0, 76, 139)], 64, GridAxis.Z);
            using var batches = new FusionChunkIntegrator(() => new FusionBatchIntegrator(fixture.Views, .125, .01,
                new FusionIntegrationPlan(16, 64), null, ComputeBackend.Cpu, default), grid.OpenReader(), 32, default, doubleBuffered: true);
            var first = batches.Integrate(32);
            var expected = first.ToArray();
            var second = batches.Integrate(32);
            Check(first.Count > 0 && !ReferenceEquals(first.Array, second.Array) && first.SequenceEqual(expected),
                "The next integration overwrote a buffer still owned by checkpoint persistence");
        });
        tests.Run("Preparing the next fusion batch preserves cell order across skipped chunks and short tails", () =>
        {
            var fixture = Fixture();
            var grid = new FusionCandidateGrid([new GridSpan(0, 0, 76, 139)], 64, GridAxis.Z);
            FusionBatchIntegrator Create() => new(fixture.Views, .125, .01,
                new FusionIntegrationPlan(7, 64), null, ComputeBackend.Cpu, default);
            using var serial = new FusionChunkIntegrator(Create, grid.OpenReader(), 32, default);
            using var parallel = new FusionChunkIntegrator(Create, grid.OpenReader(), 32, default, prepareAhead: true);
            var first = serial.Integrate(31);
            Check(first.Count > 0 && first.SequenceEqual(parallel.Integrate(31)), "Prepared first chunk changed");
            serial.Skip(4);
            parallel.Skip(4);
            Check(serial.Integrate(29).SequenceEqual(parallel.Integrate(29)), "Skipped grid range caused a stale read");
        });
        tests.Run("Pipelined fusion preserves complete output and lazily reuses committed chunks", () =>
        {
            var fixture = new FusionFixture();
            fixture.Project.Settings.ComputeBackend = ComputeBackend.Cpu;
            var saved = new System.Collections.Concurrent.ConcurrentDictionary<long, VolumeSample[]>();
            var builds = 0;
            var store = new DelegateFusionChunkStore((first, count, build) =>
            {
                if (saved.TryGetValue(first, out var existing))
                {
                    return existing;
                }

                var samples = build().ToArray();
                saved[first] = samples;
                Interlocked.Increment(ref builds);
                return samples;
            });
            var fusion = new DepthFusion(compute);
            var resources = new FusionResourcePlan(25600000, 100000);
            var expected = fusion.Fuse(fixture.Project, fixture.Scene, fixture.Maps, fixture.Cloud, resources, default);
            var actual = fusion.Fuse(fixture.Project, fixture.Scene, fixture.Maps, fixture.Cloud, resources, default, chunks: store);
            var initialBuilds = builds;
            var resumed = fusion.Fuse(fixture.Project, fixture.Scene, fixture.Maps, fixture.Cloud, resources, default, chunks: store);
            Check(actual.Samples.SequenceEqual(expected.Samples) && resumed.Samples.SequenceEqual(expected.Samples),
                "Pipelining or checkpoint reuse changed the complete volume");
            Check(initialBuilds > 0 && builds == initialBuilds, "Reused chunks must not invoke integration");
        });
        tests.Run("Fusion integration budgets adapt to small scenes and select Metal only for large automatic batches", () =>
        {
            var constrained = FusionIntegrationPlanning.Resolve(8L << 30, 512L << 20, maximumBufferBytes: 1L << 20);
            Check(constrained.BatchCapacity == 65536 && constrained.DepthCapacity == 262144,
                "Tiled integration exceeded the maximum device buffer");
            var small = FusionIntegrationPlanning.Resolve(8L << 30, 512L << 20, 1000, 8192);
            Check(small.BatchCapacity == 1024 && small.DepthCapacity == 8192, "Small scenes reserve oversized buffers");
            Check(small.SelectBackend(ComputeBackend.Auto) == ComputeBackend.Cpu, "Small automatic batches should use CPU");
            Check(small.SelectBackend(ComputeBackend.Metal) == ComputeBackend.Metal, "Explicit Metal was overridden");
            var large = FusionIntegrationPlanning.Resolve(8L << 30, 512L << 20);
            Check(large.BatchCapacity == 262144 && large.SelectBackend(ComputeBackend.Auto) == ComputeBackend.Auto, "Large scenes lost GPU eligibility");
        });
        tests.Run("Root compute budgets exceed 512 MiB while nested scopes retain their parent limit", () =>
        {
            var original = compute.MemoryBudgetBytes;
            using (var root = compute.BeginScope(4L << 30))
            {
                Check(compute.MemoryBudgetBytes == 4L << 30, "Root compute budget was silently capped");
                using (var child = compute.BeginScope(8L << 30))
                {
                    Check(child.MemoryBudgetBytes == root.MemoryBudgetBytes, "Nested scope escaped its budget");
                }
            }

            Check(compute.MemoryBudgetBytes == original, "Scope did not restore the previous budget");
        });
        tests.Run("Resident depth planning includes maps and work buffers without exceeding the GPU budget", () =>
        {
            const long depths = 190L * 2048 * 1152;
            var resident = FusionIntegrationPlanning.Resolve(8L << 30, 3L << 30, 31090597514, depths);
            Check(resident.ResidentDepthCount == depths, "Cliff-sized depth maps should fit once in the planned budget");
            Check(resident.CheckpointCapacity >= resident.BatchCapacity * 8, "Disk checkpoints still track individual GPU batches");
            var tiled = FusionIntegrationPlanning.Resolve(8L << 30, 512L << 20, 31090597514, depths);
            Check(tiled.ResidentDepthCount == 0, "Low-memory sessions must use bounded tiles");
            const long largeSurvey = 751L * 2048 * 1536;
            var expanded = FusionIntegrationPlanning.Resolve(42L << 30, 10L << 30, 176160768, largeSurvey, 2048 * 1536);
            Check(expanded.ResidentDepthCount == largeSurvey, "Five depth banks must fit without truncating total sample count");
            var limited = FusionIntegrationPlanning.Resolve(42L << 30, 8L << 30, 176160768, largeSurvey, 2048 * 1536);
            Check(limited.ResidentDepthCount == 0, "Extra storage slots must respect the compute budget");
            const long eagleDepths = 290L * 2048 * 1152;
            var banked = FusionIntegrationPlanning.Resolve(42L << 30, 10L << 30, 176160768, eagleDepths, 2048 * 1152);
            Check(banked.ResidentDepthCount == eagleDepths, "A depth set above 2 GiB must use resident banks");
        });
        tests.Run("Fusion progress lists preparation, integration and saving with optional cleanup", () =>
        {
            foreach (var cleanup in new[] { false, true })
            {
                var update = FusionProgressPlan.Create(FusionPhase.Integration, cleanup, "working", 500, 1000);
                Check(update.Steps![update.StepIndex!.Value] == "Integrate volume", "The active phase is missing");
                Check(update.Steps.Contains("Clean up islands") == cleanup, "Disabled cleanup must not be a progress step");
                Check(update.Steps[^1] == "Save volume" && update.StepIndex < update.Steps.Length - 1, "Integration must not finish the stage");
            }
        });
        tests.Run("Skipping reused fusion checkpoints preserves the next grid cell", () =>
        {
            var spans = new[] { new GridSpan(1, 2, -100, 100), new GridSpan(3, 4, 7, 5000) };
            var grid = new FusionCandidateGrid(spans, 5195, GridAxis.Z);
            var reader = grid.OpenReader();
            reader.Skip(211);
            var cells = new Grid[5];
            Check(reader.Read(cells) == 5 && cells.SequenceEqual(grid.Skip(211).Take(5)), "Resume skipped or repeated candidate cells");
        });
        tests.Run("Fusion progress reports phase boundaries without duplicate checkpoint completion events", () =>
        {
            var updates = new List<OperationProgress>();
            var progress = new FusionPlanningProgress(updates.Add);
            progress.Start(FusionPhase.Integration, 1000, "grid samples");
            for (var count = 0; count <= 1000; count++)
            {
                progress.Advance(count);
                progress.Advance(count);
            }

            Check(updates[0].Completed == 0 && updates[^1].Completed == 1000, "Throttling lost the first or final update");
            Check(updates.Count(update => update.Completed == 1000) == 1, "Saving a checkpoint repeats its final GPU batch event");
            progress.Start(FusionPhase.Save, 1, "volume");
            progress.Advance(1);
            Check(updates[^2].Completed == 0 && updates[^1].Completed == 1, "The next phase lost its boundaries");
        });
        tests.Run("Grouped fusion checkpoints resume without rebuilding or changing the volume", () =>
        {
            var fixture = new FusionFixture();
            fixture.Project.Settings.ComputeBackend = ComputeBackend.Cpu;
            var chunks = new FusionTestChunkStore();
            var fusion = new DepthFusion(compute);
            var resources = new FusionResourcePlan(25600000, 100000);
            var first = fusion.Fuse(fixture.Project, fixture.Scene, fixture.Maps, fixture.Cloud, resources, default, chunks: chunks, grids: chunks);
            var builds = chunks.Builds;
            var resumed = fusion.Fuse(fixture.Project, fixture.Scene, fixture.Maps, fixture.Cloud, resources, default, chunks: chunks, grids: chunks,
                preview: _ => throw new InvalidOperationException("Disabled fusion preview was published"), previewRequested: () => false);
            Check(builds > 0 && chunks.Builds == builds && chunks.GridBuilds == 1, "Saved integration checkpoints were rebuilt");
            Check(resumed.Samples.SequenceEqual(first.Samples), "Resuming changed the integrated volume");
        });
        tests.Run("Cancellation inside a grouped fusion checkpoint cannot publish partial samples", () =>
        {
            var fixture = Fixture();
            using var stop = new CancellationTokenSource();
            using var integration = new FusionBatchIntegrator(fixture.Views, .125, .01,
                new FusionIntegrationPlan(16, 64), null, ComputeBackend.Cpu, stop.Token);
            var grid = new FusionCandidateGrid([new GridSpan(0, 0, 76, 139)], 64, GridAxis.Z);
            using var group = new FusionChunkIntegrator(() => integration, grid.OpenReader(), 64, stop.Token);
            var store = new FusionTestChunkStore();
            try
            {
                store.ReadOrBuild(0, 64, () => group.Integrate(64, _ => stop.Cancel()));
                throw new InvalidOperationException("Cancelled integration returned a checkpoint");
            }
            catch (OperationCanceledException)
            {
            }

            Check(store.Builds == 0, "A partial group became a reusable checkpoint");
        });
        tests.Run("Volume block encoding matches individual records without reflection or padding", () =>
        {
            var codec = new VolumeRecordCodec();
            var source = Enumerable.Range(0, 4097).Select(index => new VolumeSample
            {
                X = -index,
                Y = int.MaxValue - index,
                Z = index,
                Distance = index * -.03125f,
                Views = index % 190
            }).ToArray();
            var expected = new byte[source.Length * codec.Size];
            for (var index = 0; index < source.Length; index++)
            {
                codec.Encode(source[index], expected.AsSpan(index * codec.Size, codec.Size));
            }

            var actual = new byte[expected.Length];
            codec.EncodeBlock(source, actual);
            var restored = new VolumeSample[source.Length];
            codec.DecodeBlock(actual, restored);
            Check(Unsafe.SizeOf<VolumeSample>() == 20 && actual.SequenceEqual(expected), "Native record layout changed the binary contract");
            Check(restored.SequenceEqual(source), "Block decoding changed records");
        });
        tests.Run("Fusion volume records contain no managed references and retain the explicit binary layout", () =>
        {
            Check(!RuntimeHelpers.IsReferenceOrContainsReferences<VolumeSample>(), "Voxel records must be unmanaged values");
            var codec = new VolumeRecordCodec();
            Span<byte> bytes = stackalloc byte[20];
            var sample = new VolumeSample { X = -17, Y = 19, Z = 2, Distance = -.125f, Views = 7 };
            codec.Encode(sample, bytes);
            Check(codec.Size == 20 && codec.Decode(bytes).Equals(sample), "Binary contract changed");
        });
        tests.Run("Tiled CPU fusion preserves full-camera evidence across split windows and empty batches", () => Compare(ComputeBackend.Cpu));
        tests.Run("Fusion grid span reads cross buffer boundaries and Int32 endpoints without changing order", () =>
        {
            foreach (var axis in Enum.GetValues<GridAxis>())
            {
                var ranges = Enumerable.Range(0, 4100).Select(index => new GridSpan(index, -2, -1, 1)).ToList();
                ranges.Add(new GridSpan(5000, 0, int.MaxValue - 2, int.MaxValue));
                var grid = new FusionCandidateGrid(ranges, 12303, axis);
                var expected = grid.ToArray();
                var reader = grid.OpenReader();
                var buffer = new Grid[137];
                var actual = new List<Grid>();
                int count;
                while ((count = reader.Read(buffer)) > 0)
                {
                    actual.AddRange(buffer.AsSpan(0, count).ToArray());
                }

                Check(actual.SequenceEqual(expected), "Span reader skipped or repeated cells");
            }
        });
        tests.Run("Fusion depth windows retain observations at tile edges, near the camera plane and across invalid pixels", () =>
        {
            var fixture = Fixture();
            var cells = Cells();
            var bounds = FusionBoundsBuilder.Measure(cells, .125);
            using var tiles = new FusionDepthTiles(64, default);
            tiles.Start(fixture.Views, bounds, default);
            var actual = new DepthObservation[fixture.Views.Count, cells.Length];
            var hits = new int[fixture.Views.Count, cells.Length];
            while (tiles.LoadNext())
            {
                Check(tiles.Length <= 64, "Depth upload exceeded capacity");
                foreach (var window in tiles.Windows.AsSpan(0, tiles.Count))
                {
                    var view = fixture.Views.IndexOf(window.View);
                    for (var index = 0; index < cells.Length; index++)
                    {
                        var cell = cells[index];
                        var value = window.Observe(new V3(cell.X * .125, cell.Y * .125, cell.Z * .125), .01, tiles.Depths);
                        if (value.IsValid)
                        {
                            actual[view, index] = value;
                            hits[view, index]++;
                        }
                    }
                }
            }

            for (var view = 0; view < fixture.Views.Count; view++)
            {
                for (var index = 0; index < cells.Length; index++)
                {
                    var cell = cells[index];
                    var expected = fixture.Views[view].Observe(new V3(cell.X * .125, cell.Y * .125, cell.Z * .125), .01);
                    var value = actual[view, index];
                    Check(hits[view, index] == (expected.IsValid ? 1 : 0), "Culling lost an observation or a tile voted twice");
                    Check(value.Distance == expected.Distance && value.HasFullCoverage == expected.HasFullCoverage, "Bilinear evidence changed");
                }
            }
        });
        tests.Run("Fusion block projection conservatively crops rotated cameras at large world origins", () =>
        {
            var origin = new V3(6000000, -4000000, 2000000);
            foreach (var angle in new[] { 0, .3, 1.5, Math.PI })
            {
                var cosine = Math.Cos(angle);
                var sine = Math.Sin(angle);
                var photo = new Photo { Id = "rotated", Width = 64, Height = 64, FocalPixels = 64 };
                var camera = new CameraPose
                {
                    ImageId = photo.Id,
                    Centre = origin.Array,
                    Rotation = [cosine, 0, sine, 0, 1, 0, -sine, 0, cosine]
                };
                var map = new DepthMap { ImageId = photo.Id, Width = 64, Height = 64, Depth = Enumerable.Repeat(10f, 4096).ToArray() };
                var view = new DepthView(photo, camera, map);
                foreach (var local in new[] { new V3(0, 0, 10), new V3(4.8, 0, 10), new V3(-4.8, 0, 10),
                    new V3(1000, 0, 10), new V3(0, 0, -10), new V3(0, 0, 0) })
                {
                    var centre = origin + CameraGeometry.Rotate(camera.Rotation, local);
                    var radius = new V3(.5, .5, .5);
                    var region = FusionDepthProjection.Project(view, new FusionBounds(centre - radius, centre + radius), origin);
                    if (local.X == 0 && local.Z == 10)
                    {
                        Check(region.Count > 0 && region.Count < map.SampleCount / 4, "Central block did not crop the camera");
                    }

                    var depths = new float[region.Count];
                    for (var row = 0; row < region.Height; row++)
                    {
                        map.ReadDepth((region.Top + row) * map.Width + region.Left, depths.AsSpan(row * region.Width, region.Width));
                    }

                    var window = new FusionDepthWindow(view, region, 0);
                    for (var x = -1; x <= 1; x++)
                    {
                        for (var y = -1; y <= 1; y++)
                        {
                            for (var z = -1; z <= 1; z++)
                            {
                                var world = centre + new V3(x * .5, y * .5, z * .5);
                                var actual = window.Observe(world, .01, depths);
                                var expected = view.Observe(world, .01);
                                var sameDepth = actual.Distance == expected.Distance && actual.CameraDepth == expected.CameraDepth;
                                Check(sameDepth && actual.HasFullCoverage == expected.HasFullCoverage, "Cropping changed camera evidence");
                            }
                        }
                    }
                }
            }
        });
        tests.Run("Cancelled integration cannot publish a partial pooled batch", () =>
        {
            var fixture = Fixture();
            using var stop = new CancellationTokenSource();
            using var integration = new FusionBatchIntegrator(fixture.Views, .125, .01, new FusionIntegrationPlan(1024, 64), null, ComputeBackend.Cpu, stop.Token);
            stop.Cancel();
            try
            {
                integration.Integrate(1);
                throw new InvalidOperationException("Cancelled batch returned");
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    internal void RunMetal(TestSuite tests)
    {
        using (var probe = compute.Open(ComputeBackend.Auto, default))
        {
            if (probe == null)
            {
                tests.SkipGroup("tiled fusion Metal checks: Metal is unavailable");
                return;
            }
        }

        tests.Run("Metal fusion requires local surface support across tiles and resident banks", () =>
        {
            CheckLocalSupport(ComputeBackend.Metal, 0);
            CheckLocalSupport(ComputeBackend.Metal, 8192);
        });

        tests.Run("Pipelined Metal fusion retains its session and exact samples across checkpoint worker tasks", () =>
        {
            var fixture = Fixture();
            var grid = new FusionCandidateGrid([new GridSpan(0, 0, 76, 139)], 64, GridAxis.Z);
            var plan = new FusionIntegrationPlan(16, 64, fixture.Views.Sum(view => view.Map.SampleCount));
            var expected = new List<VolumeSample>();
            using (var serial = new FusionChunkIntegrator(() => new FusionBatchIntegrator(fixture.Views, .125, .01,
                plan, compute, ComputeBackend.Metal, default), grid.OpenReader(), 16, default))
            {
                for (var first = 0; first < 64; first += 16)
                {
                    expected.AddRange(serial.Integrate(16));
                }
            }

            using var batches = new FusionChunkIntegrator(() => new FusionBatchIntegrator(fixture.Views, .125, .01,
                plan, compute, ComputeBackend.Metal, default), grid.OpenReader(), 16, default, doubleBuffered: true);
            using var pipeline = new FusionChunkPipeline(new DelegateFusionChunkStore((first, count, build) => build().ToArray()));
            var actual = new List<VolumeSample>();
            for (var first = 0; first < 64; first += 16)
            {
                actual.AddRange(pipeline.ReadOrBuild(first, 16, () => batches.Integrate(16)));
            }

            pipeline.Dispose();
            Check(expected.Count > 0 && actual.SequenceEqual(expected), "Worker-task handoff changed Metal fusion output");
        });
        tests.Run("Cached Metal fusion skips grid planning and depth uploads", () =>
        {
            var fixture = new FusionFixture();
            fixture.Project.Settings.ComputeBackend = ComputeBackend.Metal;
            var counts = fixture.Maps.Select(map => new CountingDepthSamples(map.Depth)).ToArray();
            for (var index = 0; index < counts.Length; index++)
            {
                fixture.Maps[index].Samples = counts[index];
            }

            var chunks = new FusionTestChunkStore();
            var fusion = new DepthFusion(compute);
            var resources = new FusionResourcePlan(25600000, 100000);
            var expected = fusion.Fuse(fixture.Project, fixture.Scene, fixture.Maps, fixture.Cloud, resources, default, chunks: chunks, grids: chunks);
            var reads = counts.Sum(value => value.ReadSamples);
            Check(reads > 0, "Initial Metal fusion did not load depths");
            var actual = fusion.Fuse(fixture.Project, fixture.Scene, fixture.Maps, fixture.Cloud, resources, default, chunks: chunks, grids: chunks);
            Check(counts.Sum(value => value.ReadSamples) == reads && chunks.GridBuilds == 1, "Cached fusion reloaded depth maps or planned its grid");
            Check(actual.Samples.SequenceEqual(expected.Samples), "Cached fusion changed volume records");
        });
        tests.Run("Metal compact readback preserves sparse, dense and empty tails exactly", () =>
        {
            const int count = 65539;
            var fixture = new FusionFixture();
            var batches = new List<Grid[]>();
            var references = new List<List<VolumeSample>>();
            foreach (var stride in new[] { 1, 7, 7, 0, 1 })
            {
                var cells = new Grid[count];
                for (var index = 0; index < count; index++)
                {
                    var observed = stride > 0 && (stride == 1 || index % stride == 1);
                    cells[index] = observed ? new Grid(index % 9 - 4, index % 7 - 3, 80) : new Grid(0, 0, -1);
                }

                var expected = new List<VolumeSample>();
                using (var reference = new FusionBatchIntegrator(fixture.Views, .125, .01,
                    new FusionIntegrationPlan(1024, 8192, 8192), compute, ComputeBackend.Metal, default))
                {
                    for (var first = 0; first < count; first += reference.Capacity)
                    {
                        var length = Math.Min(reference.Capacity, count - first);
                        cells.AsSpan(first, length).CopyTo(reference.Cells);
                        expected.AddRange(reference.Integrate(length));
                    }
                }

                batches.Add(cells);
                references.Add(expected);
            }

            foreach (var residentDepths in new[] { 0, 8192 })
            {
                using var integration = new FusionBatchIntegrator(fixture.Views, .125, .01,
                    new FusionIntegrationPlan(count, 4096, residentDepths), compute, ComputeBackend.Metal, default);
                for (var batch = 0; batch < batches.Count; batch++)
                {
                    batches[batch].CopyTo(integration.Cells, 0);
                    var actual = integration.Integrate(count);
                    Check(actual.SequenceEqual(references[batch]), $"Compaction changed batch {batch}: {actual.Count} vs {references[batch].Count}");
                }
            }
        });
        tests.Run("CPU and Metal integration preserve evidence across many cameras and partial batches", CompareManyCameras);
        tests.Run("Resident Metal fusion matches tiled evidence and never rereads maps between batches", () =>
        {
            using var scope = compute.BeginScope(16L << 20);
            var fixture = Fixture();
            var counts = fixture.Views.Select(view => new CountingDepthSamples(view.Map.Depth)).ToArray();
            for (var index = 0; index < counts.Length; index++)
            {
                fixture.Views[index].Map.Samples = counts[index];
            }

            var cells = Cells();
            VolumeSample[] expected;
            using (var tiled = new FusionBatchIntegrator(fixture.Views, .125, .01,
                new FusionIntegrationPlan(1024, 64), compute, ComputeBackend.Metal, default))
            {
                cells.CopyTo(tiled.Cells, 0);
                expected = tiled.Integrate(cells.Length).ToArray();
            }

            var before = counts.Sum(value => value.ReadSamples);
            var total = counts.Sum(value => value.Count);
            using var resident = new FusionBatchIntegrator(fixture.Views, .125, .01,
                new FusionIntegrationPlan(1024, 64, total, ResidentBankCapacity: fixture.Views.Max(view => view.Map.SampleCount)), compute, ComputeBackend.Metal, default);
            Check(counts.Sum(value => value.ReadSamples) - before == total, "Depth maps should load exactly once");
            before = counts.Sum(value => value.ReadSamples);
            cells.CopyTo(resident.Cells, 0);
            for (var repeat = 0; repeat < 3; repeat++)
            {
                Check(resident.Integrate(cells.Length).SequenceEqual(expected), "Resident depth maps changed signed distances or support");
            }

            Check(counts.Sum(value => value.ReadSamples) == before, "Resident integration reread depths");
            resident.Cells[0] = new Grid(0, 0, -80);
            Check(resident.Integrate(1).Count == 0, "An invisible batch returned stale resident results");
        });
        tests.Run("Metal fusion accumulates split depth uploads within a budget smaller than all maps", () =>
        {
            using var scope = compute.BeginScope(65536);
            Compare(ComputeBackend.Metal);
            Check(scope.Devices.Length == 1, "Tiled integration silently fell back to CPU");
        });
        tests.Run("Automatic fusion allocation failure restarts safely on CPU", () =>
        {
            using var scope = compute.BeginScope(16);
            Compare(ComputeBackend.Auto);
        });
        tests.Run("Automatic fusion discards partial GPU sums after a later upload fails", () =>
            Compare(ComputeBackend.Auto, new FailingFusionComputeService(compute)));
        tests.Run("Metal fusion gives the same field across depth tile capacities", () =>
        {
            var fixture = Fixture();
            var cells = Cells();
            VolumeSample[] Execute(int capacity)
            {
                using var integration = new FusionBatchIntegrator(fixture.Views, .125, .01,
                    new FusionIntegrationPlan(16384, capacity), compute, ComputeBackend.Metal, default);
                cells.CopyTo(integration.Cells, 0);
                return integration.Integrate(cells.Length).ToArray();
            }
            Check(Execute(64).SequenceEqual(Execute(32768)), "Splitting camera uploads altered the GPU field");
        });
    }

    private void CheckLocalSupport(ComputeBackend backend, int residentDepths)
    {
        var views = new List<DepthView>();
        foreach (var depth in new[] { 99.25f, 100.75f })
        {
            var photo = new Photo { Width = 64, Height = 64, FocalPixels = 800 };
            var camera = new CameraPose { FocalPixels = 800 };
            var map = new DepthMap { Width = 64, Height = 64, Depth = Enumerable.Repeat(100f, 4096).ToArray() };
            for (var row = 0; row < map.Height; row++)
            {
                Array.Fill(map.Depth, depth, row * map.Width, 24);
            }

            views.Add(new DepthView(photo, camera, map));
        }

        var plan = new FusionIntegrationPlan(16, 64, residentDepths, ResidentBankCapacity: 4096);
        var unsupported = new Grid(-16, 0, 800);
        using (var integration = new FusionBatchIntegrator(views, .125, .01, plan, compute, backend, default, requireLocalSupport: true))
        {
            // At x = -2 m the two broad truncation bands cancel at a fictitious
            // surface. At x = 0 both cameras actually measured the surface.
            integration.Cells[0] = unsupported;
            integration.Cells[1] = new Grid(0, 0, 799);
            integration.Cells[2] = new Grid(0, 0, 800);
            integration.Cells[3] = new Grid(0, 0, 801);
            var retained = integration.Integrate(4);
            Check(retained.Count == 3 && retained.All(sample => sample.X == 0 && sample.Views == 2),
                "Only the coherent distant surface retains its interpolation band");
            Check(retained[0].Distance > 0 && retained[2].Distance < 0, "The retained field crosses the measured surface");
            Check(Math.Abs(retained[1].Distance) < 1e-5, "A well-supported distant surface remains at its measured depth");
        }

        using var standard = new FusionBatchIntegrator(views, .125, .01, plan, compute, backend, default);
        standard.Cells[0] = unsupported;
        Check(standard.Integrate(1).Count == 1, "Ordinary captures retain their existing truncation band");
    }

    private void CompareManyCameras()
    {
        var origin = new V3(6000000, -4000000, 2000000);
        var views = new List<DepthView>();
        for (var index = 0; index < 300; index++)
        {
            var angle = index % 12 * Math.PI / 6;
            var photo = new Photo { Id = index.ToString(), Width = 32, Height = 32, FocalPixels = 32 };
            var camera = new CameraPose
            {
                Centre = (origin + new V3(index % 5 - 2, 0, 0)).Array,
                Rotation = [Math.Cos(angle), 0, Math.Sin(angle), 0, 1, 0, -Math.Sin(angle), 0, Math.Cos(angle)]
            };
            var depths = Enumerable.Repeat(10.03f, 1024).ToArray();
            depths[index % depths.Length] = index % 2 == 0 ? 0 : float.NaN;
            views.Add(new DepthView(photo, camera, new DepthMap { Width = 32, Height = 32, Depth = depths }));
        }

        var cells = new Grid[1025];
        for (var index = 0; index < cells.Length; index++)
        {
            cells[index] = new Grid((int)(origin.X * 8) + (index % 17 - 8) * 8,
                (int)(origin.Y * 8) + (index % 5 - 2) * 8,
                (int)(origin.Z * 8) + (index % 37 - 18) * 8);
        }

        cells[0] = new Grid((int)(origin.X * 8), (int)(origin.Y * 8), (int)(origin.Z * 8) + 80);
        using var integration = new FusionBatchIntegrator(views, .125, .01,
            new FusionIntegrationPlan(cells.Length, 1024, views.Count * 1024), compute, ComputeBackend.Metal, default);
        using var cpu = new FusionBatchIntegrator(views, .125, .01,
            new FusionIntegrationPlan(cells.Length, 32768), null, ComputeBackend.Cpu, default);
        cells.CopyTo(integration.Cells, 0);
        cells.CopyTo(cpu.Cells, 0);
        foreach (var count in new[] { 1, 31, 33, 255, 257, cells.Length })
        {
            var actual = integration.Integrate(count);
            var cpuSamples = cpu.Integrate(count);
            Check(cpuSamples.Count == actual.Count, "CPU block selection changed supported coverage");
            var retained = 0;
            foreach (var cell in cells.AsSpan(0, count))
            {
                var world = new V3(cell.X * .125, cell.Y * .125, cell.Z * .125);
                var value = new FusionAccumulator();
                foreach (var view in views)
                {
                    value.Add(view.Observe(world, .01), view.Focal, .01, .125);
                }

                if (value.Support < 2)
                {
                    continue;
                }

                Check(retained < actual.Count, "Integration removed a supported voxel");
                var sample = actual[retained++];
                Check(sample.X == cell.X && sample.Y == cell.Y && sample.Z == cell.Z && sample.Views == value.Support,
                    "Integration changed ordering or camera support");
                Check(Math.Abs(sample.Distance - value.Sum / value.Weight) < 2e-5, "Integration changed the field");
                var cpuSample = cpuSamples[retained - 1];
                Check(cpuSample.X == sample.X && cpuSample.Y == sample.Y && cpuSample.Z == sample.Z && cpuSample.Views == value.Support,
                    "CPU block selection changed camera evidence");
                Check(cpuSample.Distance == (float)(value.Sum / value.Weight), "CPU block selection changed the reference field");
            }

            Check(retained > 0 && retained == actual.Count, "Integration added unsupported voxels");
        }
    }

    private void Compare(ComputeBackend backend, IComputeService? service = null)
    {
        var fixture = Fixture();
        var cells = Cells();
        using var integration = new FusionBatchIntegrator(fixture.Views, .125, .01,
            new FusionIntegrationPlan(1024, 64), service ?? compute, backend, default);
        cells.CopyTo(integration.Cells, 0);
        var actual = integration.Integrate(cells.Length).ToArray();
        var expected = new List<VolumeSample>();
        foreach (var cell in cells)
        {
            var world = new V3(cell.X * .125, cell.Y * .125, cell.Z * .125);
            var value = new FusionAccumulator();
            foreach (var view in fixture.Views)
            {
                value.Add(view.Observe(world, .01), view.Focal, .01, .125);
            }

            if (value.Support >= 2)
            {
                expected.Add(new VolumeSample { X = cell.X, Y = cell.Y, Z = cell.Z, Distance = (float)(value.Sum / value.Weight), Views = value.Support });
            }
        }

        Check(expected.Count > 0 && actual.Length == expected.Count, "Supported coverage differs");
        for (var index = 0; index < actual.Length; index++)
        {
            var a = actual[index];
            var e = expected[index];
            Check(a.X == e.X && a.Y == e.Y && a.Z == e.Z && a.Views == e.Views, "Ordering or support differs");
            Check(Math.Abs(a.Distance - e.Distance) < 2e-5, "Signed distance differs");
        }

        integration.Cells[0] = new Grid(0, 0, -80);
        Check(integration.Integrate(1).Count == 0, "Empty batch leaked previous GPU state");
    }

    private FusionFixture Fixture()
    {
        var fixture = new FusionFixture();
        foreach (var depth in new[] { 7f, 10.03f, 11f, 0f, float.NaN })
        {
            var id = "additional-" + fixture.Views.Count;
            var photo = new Photo { Id = id, Width = 64, Height = 64, FocalPixels = 64 };
            var camera = new CameraPose { ImageId = id, Centre = [0, 0, 0] };
            var map = new DepthMap { ImageId = id, Width = 64, Height = 64, Depth = Enumerable.Repeat(depth, 4096).ToArray() };
            fixture.Views.Add(new DepthView(photo, camera, map));
        }

        fixture.Maps[0].Depth[32 * 64 + 32] = 0;
        fixture.Maps[1].Depth[31 * 64 + 31] = 20;
        return fixture;
    }

    private Grid[] Cells()
    {
        var cells = new List<Grid> { new(0, 0, -1), new(0, 0, 0), new(0, 0, 1), new(10000, 0, 80) };
        for (var z = 76; z <= 84; z++)
        {
            for (var x = -32; x <= 32; x += 4)
            {
                for (var y = -32; y <= 32; y += 16)
                {
                    cells.Add(new Grid(x, y, z));
                }
            }
        }

        return cells.ToArray();
    }
}
