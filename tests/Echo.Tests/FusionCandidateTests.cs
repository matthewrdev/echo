using Echo.Fusion;
using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Tests;

public sealed class FusionCandidateTests
{
    public FusionCandidateTests()
    {
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Fusion survey preserves all three sample sequences across uneven block and worker boundaries", () => InDirectory(VerifySurvey));
        tests.Run("Fusion span counting sort preserves signed order and falls back on wide columns", VerifySpanSort);
        tests.Run("Fusion bitmap counts each halo cell at most once across threads, collisions and retries", VerifyBitmap);
        tests.Run("Fusion crop preserves complete blocks, partial blocks and the original cloud on a no-op", () => InDirectory(directory =>
        {
            using var data = new BulkDataSession(262144, 0);
            using var work = new WorkBuffers(data, directory);
            var cloud = new DenseCloudData
            {
                Samples = work.List(new DenseRecordCodec()),
                InputSamples = 20000,
                ImageIds = ["left", "right"]
            };
            for (var index = 0; index < 16391; index++)
            {
                cloud.Samples.Add(new DenseSample(index, 0, 0, (byte)(index % 251), 2, 3, index % 2, index * .125f));
            }

            var outside = new RegionCropFilter([new ExclusionRegion { CentreX = -100 }]);
            var unchanged = FusionExclusions.Filter(cloud, outside, default, work);
            Check(ReferenceEquals(cloud, unchanged), "An unnecessary crop copy was created");

            var crop = new RegionCropFilter([
                new ExclusionRegion { CentreX = 9000, Width = 8000.5 },
                new ExclusionRegion { CentreX = 16387 }
            ]);
            var filtered = FusionExclusions.Filter(cloud, crop, default, work);
            var expected = cloud.Samples.Where(sample => (sample.X is < 5000 or > 13000) && sample.X != 16387);
            Check(filtered.Samples.SequenceEqual(expected), "Cropping lost a block or reordered retained samples");
            Check(filtered.InputSamples == cloud.InputSamples && filtered.ImageIds.SequenceEqual(cloud.ImageIds),
                "Cropping changed source provenance");
            Check(cloud.Samples.Count == 16391 && cloud.Samples[5000].X == 5000, "Cropping modified the input cloud");
        }));
        tests.Run("Automatic fusion chooses the same resolution and ordered spans with or without bitmap storage", () =>
            InDirectory(directory =>
            {
                var fixture = RandomCloud();
                var samples = fixture.Cloud.Samples.ToArray();
                fixture.Cloud.Samples = Enumerable.Range(0, 131117).Select(i => samples[i % samples.Length]).ToArray();
                var plan = new FusionResourcePlan(128L << 20, 20000);
                var settings = fixture.Project.Settings;
                settings.FusionVoxelSize = 0;
                var expected = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, settings, plan, default);
                using var session = new BulkDataSession(64L << 20, 0);
                using var work = new WorkBuffers(session, directory);
                var actual = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, settings, plan, default, work: work);
                Check(expected.VoxelSize > expected.RequestedVoxelSize, "The fixture needs a resolution retry");
                Check(actual.VoxelSize == expected.VoxelSize, "A probe changed the selected resolution");
                Check(actual.Keys.Axis == expected.Keys.Axis && actual.Keys.Spans.SequenceEqual(expected.Keys.Spans),
                    "The bitmap changed the final grid");
            }));
        tests.Run("Fusion preflight rejects only resolutions whose exact subset exceeds capacity", () =>
        {
            var fixture = RandomCloud();
            var sample = new DenseCloudData
            {
                ImageIds = fixture.Cloud.ImageIds,
                Samples = fixture.Cloud.Samples.Where((_, index) => index % 4 == 0).ToArray()
            };
            var options = new FusionGridPlanningOptions(2, 47);
            var sources = fixture.Views.ToArray();
            var full = FusionCandidatePlanner.Build(fixture.Cloud, sources, .01, .125, 1000000,
                options, default, null, new FusionPlanningProgress(null))!;
            var rays = sample.Samples.Select(point => FusionRayCoverage.Prepare(point, sources, .01)).ToArray();
            Check(FusionGridProbe.Exceeds(rays, .125, 1, options, default, null),
                "The subset should reject an impossible capacity");
            Check(!FusionGridProbe.Exceeds(rays, .125, full.Count, options, default, null),
                "A subset must never reject a resolution that fits the full grid");
        });
        tests.Run("Expanded fusion preflight retains exact rays on uneven sample strides", () =>
        {
            var fixture = RandomCloud();
            var sources = fixture.Views.ToArray();
            var initial = FusionGridProbe.Sample(fixture.Cloud, sources, .01, 7, default);
            var doubled = FusionGridProbe.Sample(fixture.Cloud, sources, .01, 14, default, initial);
            Check(doubled.SequenceEqual(FusionGridProbe.Sample(fixture.Cloud, sources, .01, 14, default)),
                "Doubling the sample on retry moved a witness");
            var expanded = FusionGridProbe.Sample(fixture.Cloud, sources, .01, 28, default, initial);
            var direct = FusionGridProbe.Sample(fixture.Cloud, sources, .01, 28, default);
            Check(expanded.SequenceEqual(direct), "Progressive sampling moved a witness");
            Check(FusionGridProbe.SampleCount(1000000, 0) == 0, "Probe ignored the memory limit");
        });
        tests.Run("Reusable fusion rays give exact capacity decisions across resolutions", () =>
        {
            var fixture = RandomCloud();
            var sources = fixture.Views.ToArray();
            var rays = fixture.Cloud.Samples.Select(point => FusionRayCoverage.Prepare(point, sources, .01)).ToArray();
            var options = new FusionGridPlanningOptions(3, 64, GridAxis.X);
            foreach (var voxel in new[] { .125, .125 * Math.Sqrt(2), .25 })
            {
                var grid = FusionCandidatePlanner.Build(fixture.Cloud, sources, .01, voxel, 1000000,
                    options, default, null, new FusionPlanningProgress(null))!;
                Check(!FusionGridProbe.Exceeds(rays, voxel, grid.Count, options, default, null), "Exact fit was rejected");
                Check(FusionGridProbe.Exceeds(rays, voxel, grid.Count - 1, options, default, null), "One-cell overflow was missed");
            }
        });
        tests.Run("Compressed fusion grids retain 64-bit counts without expanding their cells", () =>
        {
            var ranges = new[] { new GridSpan(1, 2, 0, int.MaxValue), new GridSpan(3, 4, -5, 5) };
            var grid = new FusionCandidateGrid(ranges, (long)int.MaxValue + 12, GridAxis.X);
            Check(grid.Count > int.MaxValue, "Large candidate grids must not overflow a 32-bit counter");
            Check(grid.Take(3).SequenceEqual(new[] { new Grid(0, 1, 2), new Grid(1, 1, 2), new Grid(2, 1, 2) }),
                "Only the requested cells are expanded and restored to world axes");
        });
        tests.Run("Parallel fusion slices preserve negative columns, ties, gaps and exact capacity", () => InDirectory(directory =>
        {
            using var session = new BulkDataSession(64L << 20, 0);
            using var work = new WorkBuffers(session, directory);
            using var files = work.TemporaryRecords(new GridSpanRecordCodec(), preferResident: true);
            var ranges = Enumerable.Range(0, 40000)
                .Select(i => new GridSpan(i / 4000 - 5, i / 4 % 1000 - 500, i % 4 * 6, i % 4 * 6 + 1)).ToArray();
            var input = files.Write(ranges);
            var second = files.Write(ranges.Select(span => span with { FirstZ = span.FirstZ + 2, LastZ = span.LastZ + 3 }));
            var options = new FusionGridPlanningOptions(4, 1024);
            var progress = new FusionPlanningProgress(null);
            var merged = FusionRangeMerge.Merge([input, second], FusionPhase.Merge, options,
                200000, work, progress, default, []).ToArray();
            Check(merged.SequenceEqual(ranges.Select(span => span with { LastZ = span.LastZ + 3 })),
                "Merging a column across workers lost a touching interval");
            var single = new FusionGridRuns(files, default);
            foreach (var phase in new[] { FusionPhase.HaloExpansion, FusionPhase.HaloCompletion })
            {
                var expected = single.StreamSorted(Enumerable.Range(-1, 4).Select(shift =>
                    ranges.Select(span => phase == FusionPhase.HaloExpansion
                        ? span with
                        {
                            X = span.X + shift
                        } : span with
                        {
                            Y = span.Y + shift
                        }))).ToArray();
                var cells = expected.Sum(span => span.CellCount);
                var actual = FusionRangeMerge.Merge([input], phase, options, cells, work, progress, default, []).ToArray();
                Check(actual.SequenceEqual(expected), "Parallel halo differs from the streamed merge");
                try
                {
                    FusionRangeMerge.Merge([input], phase, options, cells - 1, work, progress, default, [], countOnly: true).ToArray();
                    throw new InvalidOperationException("The capacity check accepted an extra cell");
                }
                catch (FusionGridCapacityException)
                {
                }
            }
        }));
        tests.Run("Parallel fusion range merging retains every ray cell and extraction neighbour", () => InDirectory(directory =>
        {
            var fixture = RandomCloud();
            var expected = Reference(fixture, .125);
            foreach (var axis in Enum.GetValues<GridAxis>())
            {
                Grid[]? previous = null;
                foreach (var workers in new[] { 1, 4 })
                {
                    using var session = new BulkDataSession(65536, 0);
                    var work = new WorkBuffers(session, Path.Combine(directory, $"{axis}-{workers}"));
                    var actual = FusionCandidatePlanner.Build(fixture.Cloud, fixture.Views.ToArray(), .01, .125, 1000000,
                        new FusionGridPlanningOptions(workers, 47, axis), default, work, new FusionPlanningProgress(null));
                    Check(actual != null && actual.Count == expected.Length && actual.ToHashSet().SetEquals(expected),
                        "All cells must match the geometric reference across axes and many tiny runs");
                    var ordered = actual!.ToArray();
                    Check(previous == null || previous.SequenceEqual(ordered), "Worker scheduling must not change output ordering");
                    previous = ordered;
                    Check(!Directory.EnumerateFiles(directory, "*.sqlite", SearchOption.AllDirectories).Any(), "Fusion planning must not open a shared database");
                    Check(!Directory.EnumerateFiles(directory, "run-*.bin", SearchOption.AllDirectories).Any(), "Merged scratch runs must be removed");
                }
            }
        }));
        tests.Run("Fusion planner releases all temporary runs after cancellation and disk exhaustion", () => InDirectory(directory =>
        {
            var fixture = RandomCloud();
            foreach (var diskLimit in new long[] { 0, 1024 })
            {
                using var session = new BulkDataSession(65536, diskLimit);
                var work = new WorkBuffers(session, Path.Combine(directory, "budget-" + diskLimit));
                using var cancellation = new CancellationTokenSource();
                var status = new FusionPlanningProgress(update =>
                {
                    if (diskLimit == 0 && update.Operation == FusionProgressPlan.Title(FusionPhase.HaloExpansion))
                    {
                        cancellation.Cancel();
                    }
                });
                try
                {
                    FusionCandidatePlanner.Build(fixture.Cloud, fixture.Views.ToArray(), .01, .125, 1000000,
                        new FusionGridPlanningOptions(3, 47), cancellation.Token, work, status);
                    throw new InvalidOperationException("Expected the planner to stop");
                }
                catch (OperationCanceledException) when (diskLimit == 0)
                {
                }
                catch (EchoException error) when (diskLimit != 0)
                {
                    Check(error.Message.Contains("scratch-disk budget"), "Disk pressure must remain actionable");
                }

                Check(session.Statistics.ScratchBytes == 0, "Deleting scratch runs must release the shared disk budget");
                Check(!Directory.EnumerateFiles(directory, "run-*.bin", SearchOption.AllDirectories).Any(), "Cancellation must not leak runs");
            }
        }));
        tests.Run("Parallel fusion reports invalid samples without wrapping the useful error", () => InDirectory(directory =>
        {
            var fixture = RandomCloud();
            fixture.Cloud.Samples[0] = new DenseSample(float.NaN, 0, 0, 0, 0, 0, 0, 1);
            using var session = new BulkDataSession(65536, 0);
            var work = new WorkBuffers(session, directory);
            try
            {
                FusionCandidatePlanner.Build(fixture.Cloud, fixture.Views.ToArray(), .01, .125, 1000000,
                    new FusionGridPlanningOptions(4, 47), default, work, new FusionPlanningProgress(null));
                throw new InvalidOperationException("Expected invalid point rejection");
            }
            catch (EchoException error)
            {
                Check(error.Message.Contains("non-finite"), "The original failure should reach the UI");
            }

            Check(session.Statistics.ScratchBytes == 0, "Failed parallel workers must release temporary files");
        }));
        tests.Run("Sequential scratch owns only its new files and releases its disk reservation", () => InDirectory(directory =>
        {
            var existing = Path.Combine(directory, "run-0.bin");
            File.WriteAllText(existing, "existing file");
            using var session = new BulkDataSession(65536, 1024);
            using (var records = session.TemporaryRecords(directory, new IntRecordCodec()))
            {
                var file = records.Write(Enumerable.Range(0, 128));
                Check(file.Read().SequenceEqual(Enumerable.Range(0, 128)), "Sequential binary records must round trip");
                Check(session.Statistics.ScratchBytes == 512, "Live scratch must share the session disk budget");
                records.Delete(file);
                Check(session.Statistics.ScratchBytes == 0, "Discarded files must release their budget immediately");
            }

            Check(File.ReadAllText(existing) == "existing file", "Scratch cleanup must not touch pre-existing files");
        }));
        tests.Run("Resident scratch spills within its budget and shared readers preserve records", () => InDirectory(directory =>
        {
            using var session = new BulkDataSession(1024 * 1024, 0);
            using var records = session.TemporaryRecords(directory, new IntRecordCodec(), preferResident: true);
            var small = records.Write(Enumerable.Range(0, 10000));
            Check(session.Statistics.WrittenBytes == 0 && session.Statistics.ScratchBytes == 0,
                "A small sort run unnecessarily touched disk");
            Check(small.ReadShared().SequenceEqual(Enumerable.Range(0, 10000)), "Resident records changed");
            records.Delete(small);
            Check(session.Statistics.ResidentBytes <= 65536, "Released scratch exceeded its reusable cache page");
            var spilled = records.Write(Enumerable.Range(0, 600000));
            Check(session.Statistics.WrittenBytes is > 0 and < 600000 * 4 && session.Statistics.PeakResidentBytes <= 1024 * 1024,
                "Spill wrote the resident prefix or exceeded the memory budget");
            Check(spilled.Read().SequenceEqual(Enumerable.Range(0, 600000)), "Hybrid sequential records changed");
            var reads = Enumerable.Range(0, 4).Select(_ => spilled.ReadShared().GetEnumerator()).ToArray();
            try
            {
                var before = session.Statistics.ReadBytes;
                for (var index = 0; index < 600000; index++)
                {
                    foreach (var reader in reads)
                    {
                        Check(reader.MoveNext() && reader.Current == index, "Shared merge cursors changed records");
                    }
                }

                Check(session.Statistics.ReadBytes - before <= 600000 * 4 + 65536, "Shared cursors reread identical disk pages");
            }
            finally
            {
                foreach (var reader in reads)
                {
                    reader.Dispose();
                }
            }

            records.Delete(spilled);
            Check(session.Statistics.ScratchBytes == 0 && session.Statistics.ResidentBytes <= 1024 * 1024, "Spilled scratch leaked resources");
            session.Dispose();
            Check(session.Statistics.ResidentBytes == 0, "Cache disposal retained reusable scratch pages");
        }));
        tests.Run("Batched paged records survive page boundaries, eviction and reopening", () => InDirectory(directory =>
        {
            var source = Enumerable.Range(0, 20003).Select(index => new DenseSample(index, -index, index * .25f, 1, 2, 3, index % 2, .75f)).ToArray();
            var path = Path.Combine(directory, "cloud.bin");
            using (var session = new BulkDataSession(65536, 0))
            {
                var list = session.Open(path, new DenseRecordCodec(), true);
                list.Add(source[0]);
                list.AddRange(source.AsSpan(1));
                var actual = new DenseSample[17001];
                list.ReadRange(2001, actual);
                Check(actual.SequenceEqual(source.Skip(2001).Take(actual.Length)), "Batched reads must include dirty pages and straddling records");
            }

            using var reopened = new BulkDataSession(65536, 0);
            var saved = reopened.Open(path, new DenseRecordCodec());
            var restored = new DenseSample[source.Length];
            saved.ReadRange(0, restored);
            Check(restored.SequenceEqual(source), "Batched append must persist the count and every encoded field");
        }));
    }

    private void VerifySurvey(string directory)
    {
        using var data = new BulkDataSession(262144, 0);
        var path = Path.Combine(directory, "points.bin");
        var points = Enumerable.Range(0, 131107).Select(i => new DenseSample(i, 0, 1, 1, 2, 3, 0, .25f)).ToArray();
        using (var records = data.Open(path, new DenseRecordCodec(), writable: true))
        {
            records.AddRange(points);
        }

        using var saved = data.Open(path, new DenseRecordCodec());
        var survey = new FusionGridSurvey(saved, ["view"], 8192, 3, default);
        var footprintStride = (points.Length + 65535) / 65536;
        var axisStride = points.Length / 4096;
        Check(survey.Footprints.Samples.SequenceEqual(points.Where((_, i) => i % footprintStride == 0)), "Moved a footprint sample");
        Check(survey.Axes.Samples.SequenceEqual(points.Where((_, i) => i % axisStride == 0)), "Moved an axis sample");
        foreach (var size in new[] { 1024, 2048, 8192 })
        {
            for (var i = 0; i < size; i++)
            {
                var expected = points[i * (long)points.Length / size];
                Check(survey.Rays.Samples[i * 8192 / size] == expected, "Moved a coverage sample");
            }
        }
    }

    private void VerifySpanSort()
    {
        var random = new Random(331);
        var spans = Enumerable.Range(0, 32769).Select(i => new GridSpan(
            random.Next(-20, 20), random.Next(-20, 20), random.Next(-40, 0), i)).ToArray();
        var reference = spans.Order().ToArray();
        var scratch = new GridSpan[spans.Length + 3];
        var counts = Enumerable.Repeat(17, 64).ToArray();
        Check(FusionSpanSort.TrySort(spans, scratch, counts), "A narrow grid did not use the histogram");
        Check(scratch.AsSpan(0, spans.Length).SequenceEqual(reference), "Signed or equal-key ranges were reordered");
        GridSpan[] wide = [new(int.MaxValue, 0, 0, 1), new(int.MinValue, 0, 0, 1)];
        Check(!FusionSpanSort.TrySort(wide, scratch, counts) && wide[0].X == int.MaxValue, "Wide columns need an untouched fallback");
    }

    private void VerifyBitmap()
    {
        var fixture = RandomCloud();
        var views = fixture.Views.ToArray();
        var rays = fixture.Cloud.Samples.Select(point => FusionRayCoverage.Prepare(point, views, .01)).ToArray();
        var repeated = rays.Concat(rays).Concat(rays).ToArray();
        foreach (var words in new[] { 1, 16, 65536 })
        {
            var bitmap = new FusionHaloProbe(words);
            foreach (var voxel in new[] { .125, .25, .125 })
            {
                var exact = Reference(fixture, voxel).Length;
                var serial = bitmap.Count(rays, voxel, exact, 1, default);
                var parallel = bitmap.Count(repeated, voxel, exact, 4, default);
                Check(serial == parallel && parallel <= exact, "Overcounted a collision or a repeated halo");
                Check(bitmap.Extend(parallel, fixture.Cloud, views, .01, voxel, exact, 3, default) == parallel,
                    "Revisiting a sample in an extended probe counted its cells twice");
                Check(bitmap.Extend(parallel, fixture.Cloud, views, .01, voxel, exact, 3, default, surveyed: true) == parallel,
                    "Revisiting survey samples counted their cells twice");
                Check(words != 1 || serial == 64, "A one-word bitmap must saturate after a single halo");
            }
        }

        var dense = new FusionHaloProbe(65536);
        Check(dense.Count(repeated, .125, 1024, 4, default) > 1024, "The lower bound failed to prove a clear overflow");
        for (var i = -4; i < 4; i++)
        {
            var point = new V3(i, i + 1, i - 2);
            var adjacent = new V3(i + 1, i + 1, i - 2);
            PreparedFusionRay[] pair = [new(point, default, 0), new(adjacent, default, 0)];
            Check(dense.Count(pair, 1, 80, 1, default) == 80, "Adjacent halos must form a 5 x 4 x 4 block");
        }
    }

    private FusionFixture RandomCloud()
    {
        var fixture = new FusionFixture();
        fixture.Cloud.Samples.Clear();
        var random = new Random(917);
        for (var index = 0; index < 600; index++)
        {
            var view = index % 2;
            var point = fixture.Views[view].Point(random.Next(12, 52), random.Next(12, 52), random.Next(5, 16));
            var sample = new DenseSample((float)point.X, (float)point.Y, (float)point.Z, 0, 0, 0, view, 1);
            fixture.Cloud.Samples.Add(sample);
            fixture.Cloud.Samples.Add(sample);
        }

        return fixture;
    }

    private Grid[] Reference(FusionFixture fixture, double voxel)
    {
        var occupied = new HashSet<Grid>();
        foreach (var point in fixture.Cloud.Samples)
        {
            var view = fixture.Views[point.View];
            var world = new V3(point.X, point.Y, point.Z);
            var ray = world - view.Centre;
            var depth = CameraGeometry.Rotate(view.Inverse, ray).Z;
            var extent = ray * (Math.Max(depth * .01, depth / view.Focal * 2) / depth);
            var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(extent.X), Math.Max(Math.Abs(extent.Y), Math.Abs(extent.Z))) / voxel));
            for (var step = -steps; step <= steps; step++)
            {
                var sample = world + extent / steps * step;
                occupied.Add(new Grid((int)Math.Floor(sample.X / voxel), (int)Math.Floor(sample.Y / voxel), (int)Math.Floor(sample.Z / voxel)));
            }
        }

        var result = new HashSet<Grid>();
        foreach (var cell in occupied)
        {
            for (var x = -1; x <= 2; x++)
            {
                for (var y = -1; y <= 2; y++)
                {
                    for (var z = -1; z <= 2; z++)
                    {
                        result.Add(new Grid(cell.X + x, cell.Y + y, cell.Z + z));
                    }
                }
            }
        }

        return result.OrderBy(cell => cell.X).ThenBy(cell => cell.Y).ThenBy(cell => cell.Z).ToArray();
    }

    private void InDirectory(Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-grid-test-" + Guid.NewGuid().ToString("N"));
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
