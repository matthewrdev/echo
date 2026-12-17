using Echo.Compute;
using Echo.Models;
using Echo.Matching;
using Echo.Meshing.Visibility;

namespace Echo.Tests;

public sealed class ComputeTests
{
    private readonly IComputeService compute;

    public ComputeTests(IComputeService compute)
    {
        this.compute = compute;
    }

    internal void Run(TestSuite tests, bool requireMetal)
    {
        tests.Run("SIMD descriptor products preserve scalar distances and tails exactly", () =>
        {
            var random = new Random(482);
            foreach (var length in new[] { 1, 3, 4, 7, 8, 15, 32, 127, 128, 129 })
            {
                for (var iteration = 0; iteration < 100; iteration++)
                {
                    var left = Enumerable.Range(0, length).Select(_ => (float)(random.NextDouble() * 2 - 1)).ToArray();
                    var right = Enumerable.Range(0, length).Select(_ => (float)(random.NextDouble() * 2 - 1)).ToArray();
                    double expected = 0;
                    for (var index = 0; index < length; index++)
                    {
                        var difference = left[index] - right[index];
                        expected += difference * difference;
                    }

                    Check(DescriptorMatcher.Distance(left, right, false) == expected, "SIMD changed the ordered scalar sum");
                }
            }
        });
        tests.Run("Blocked descriptor lanes retain the original sums for both orientations", () =>
        {
            if (!System.Numerics.Vector.IsHardwareAccelerated)
            {
                return;
            }

            var random = new Random(314);
            var lanes = System.Numerics.Vector<float>.Count;
            var actual = new double[lanes];
            foreach (var length in new[] { 8, 31, 128, 129 })
            {
                var features = Enumerable.Range(0, lanes * 3 + 1).Select(_ => new Feature
                {
                    Descriptor = Enumerable.Range(0, length).Select(_ => random.NextSingle()).ToArray()
                }).ToArray();
                using var blocks = DescriptorPacking.TryPack<Feature>(features, 8)!;
                Check(!blocks.Contains(lanes * 3, length), "Partial blocks must use the scalar path");
                var left = features[^1].Descriptor;
                foreach (var reverse in new[] { false, true })
                {
                    for (var first = 0; first < lanes * 3; first += lanes)
                    {
                        blocks.Distances(left, first, reverse, actual);
                        for (var lane = 0; lane < lanes; lane++)
                        {
                            var right = features[first + lane].Descriptor;
                            var expected = DescriptorMatcher.Distance(left, right, false);
                            if (reverse)
                            {
                                expected = Math.Min(expected, DescriptorMatcher.Distance(left, right, true));
                            }

                            Check(expected == actual[lane], "Candidate accumulation order changed");
                        }
                    }
                }
            }
        });

        using (var probe = compute.Open(requireMetal ? ComputeBackend.Metal : ComputeBackend.Auto, default))
        {
            if (probe == null)
            {
                Console.WriteLine("SKIP compute parity: Metal is unavailable");
                return;
            }

            Console.WriteLine("  Compute device: " + probe.Device);
        }

        tests.Run("Metal canopy classification agrees with CPU for background depths and foreground occlusion", () =>
        {
            var fixture = new VegetationHoleRepairFixture();
            foreach (var map in fixture.Semantics.Values)
            {
                map.Vegetation[5] = 150;
                map.Rock[10] = 180;
            }
            foreach (var depth in new[] { 8f, 10f, 11f, 13f })
            {
                foreach (var map in fixture.Maps)
                {
                    map.Depth = Enumerable.Repeat(depth, 1024).ToArray();
                }

                foreach (var tolerance in new[] { 0d, 1.1 })
                {
                    fixture.Project.Settings.ComputeBackend = ComputeBackend.Cpu;
                    var cpu = SurfaceVegetationClassifier.Classify(fixture.Surface, fixture.Project, fixture.Scene, fixture.Maps,
                        fixture.Semantics, default, canopyDepthTolerance: tolerance);
                    fixture.Project.Settings.ComputeBackend = ComputeBackend.Metal;
                    var gpu = SurfaceVegetationClassifier.Classify(fixture.Surface, fixture.Project, fixture.Scene, fixture.Maps,
                        fixture.Semantics, default, compute: compute, canopyDepthTolerance: tolerance);
                    Check(cpu.SequenceEqual(gpu), $"Canopy classification changed at depth {depth}, tolerance {tolerance}");
                }
            }
        });

        tests.Run("Overlapping Metal descriptor sessions reuse immutable bytes and isolate mutations", () =>
        {
            using var scope = compute.BeginScope(16 * 1024 * 1024);
            using var first = compute.OpenForMatching(ComputeBackend.Metal, 1024, default)!;
            using var second = compute.OpenForMatching(ComputeBackend.Metal, 1024, default)!;
            float[] descriptors = [1, 2, 3];
            Check(!first.UploadDescriptor(0, descriptors), "An unseen buffer was reported as resident");
            Check(second.UploadDescriptor(0, descriptors), "The second session did not reuse the resident buffer");

            descriptors[1] = 12;
            Check(!second.UploadDescriptor(0, descriptors), "Changed descriptor bytes reused stale storage");
            Span<float> values = stackalloc float[3];
            first.Read<float>(0, values);
            Check(values.SequenceEqual([1f, 2f, 3f]), "An in-flight session lost its original input");
            second.Read<float>(0, values);
            Check(values.SequenceEqual(descriptors), "The updated descriptor buffer did not contain the new bytes");
        });
        tests.Run("Metal point tiles preserve every partial distance and index across block boundaries", () =>
        {
            CompareTiles(128, guided: false);
        });
        tests.Run("Compacting guided Metal pairs preserves every tile minimum and tie", () =>
        {
            CompareTiles(19, guided: true);
            CompareTiles(64, guided: true);
            CompareTiles(128, guided: true);
        });

        void CompareTiles(int length, bool guided)
        {
            const int leftCount = 96;
            const int columns = 67;
            const int first = 17;
            var random = new Random(127);
            var left = Enumerable.Range(0, leftCount * length).Select(_ => random.NextSingle()).ToArray();
            var right = Enumerable.Range(0, columns * length).Select(_ => random.NextSingle()).ToArray();
            left.AsSpan(first * length, length).CopyTo(left.AsSpan((first + 32) * length));
            left.AsSpan(first * length, length).CopyTo(right);
            right.AsSpan(0, length).CopyTo(right.AsSpan(15 * length));
            using var session = compute.Open(ComputeBackend.Metal, default)!;
            session.Upload<float>(0, left);
            session.Upload<float>(1, right);
            var pixels = new float[columns * 2];
            for (var i = 0; i < columns; i++)
            {
                pixels[i * 2] = i;
            }

            var lines = new float[leftCount * 4];
            for (var i = first; i < leftCount; i++)
            {
                lines[i * 4] = 1;
                lines[i * 4 + 2] = -i;
                // Cover fully populated groups, empty groups and sparse tails.
                lines[i * 4 + 3] = ((i - first) / 16) switch
                {
                    0 => 100,
                    1 => 0,
                    _ => 1
                };
            }

            session.Upload<float>(5, lines);
            session.Upload<float>(6, pixels);
            foreach (var rows in new[] { 1, 15, 16, 17, 31, 32, 33, 65 })
            {
                int[] parameters = [leftCount, columns, length, 0, first, rows, guided ? 1 : 0];
                var tiles = (rows + 15) / 16 * ((columns + 15) / 16);
                var expectedLeft = new int[tiles * 64];
                var expectedRight = new int[tiles * 32];
                session.Allocate(2, expectedLeft.Length * sizeof(int));
                session.Allocate(7, expectedRight.Length * sizeof(int));
                session.Dispatch(ComputeKernel.DescriptorTiles, tiles * 256, parameters);
                session.Read<int>(2, expectedLeft);
                session.Read<int>(7, expectedRight);

                var actualLeft = new int[expectedLeft.Length];
                var actualRight = new int[expectedRight.Length];
                Array.Fill(actualLeft, -1);
                Array.Fill(actualRight, -1);
                session.Upload<int>(2, actualLeft);
                session.Upload<int>(7, actualRight);
                var blocks = (rows + 31) / 32 * ((columns + 31) / 32);
                var kernel = guided ? ComputeKernel.GuidedDescriptorTiles : ComputeKernel.PointDescriptorTiles;
                session.Dispatch(kernel, (guided ? tiles : blocks) * 256, parameters);
                session.Read<int>(2, actualLeft);
                session.Read<int>(7, actualRight);
                Check(actualLeft.AsSpan().SequenceEqual(expectedLeft), $"Left minima changed for {kernel}, {length} components, {rows} rows");
                Check(actualRight.AsSpan().SequenceEqual(expectedRight), $"Right minima changed for {kernel}, {length} components, {rows} rows");
            }
        }

        tests.Run("Metal descriptor blocks preserve mutual, ratio, reversed and tied matches", () =>
        {
            var random = new Random(271);
            var left = new Feature[537];
            var right = new Feature[549];
            for (var i = 0; i < left.Length; i++)
            {
                left[i] = new Feature { Descriptor = Enumerable.Range(0, 128).Select(_ => (float)random.NextDouble() * .1f).ToArray() };
            }

            for (var i = 0; i < right.Length; i++)
            {
                right[i] = new Feature { Descriptor = left[i % left.Length].Descriptor.Select(value => value + .0001f).ToArray() };
            }

            right[9].Descriptor = right[8].Descriptor.ToArray();
            right[529].Descriptor = right[8].Descriptor.ToArray();
            left[530].Descriptor = left[17].Descriptor.ToArray();
            right[26].Descriptor = left[26].Descriptor.Reverse().ToArray();
            foreach (var reversed in new[] { false, true })
            {
                var cpu = DescriptorMatcher.Match<Feature>(left, right, new Settings { ComputeBackend = ComputeBackend.Cpu }, default, reversed);
                var gpu = DescriptorMatcher.Match<Feature>(left, right, new Settings { ComputeBackend = ComputeBackend.Metal }, default, reversed, compute);
                Check(cpu.Matches.Count == gpu.Matches.Count, "Match counts differ");
                for (var i = 0; i < cpu.Matches.Count; i++)
                {
                    Check(cpu.Matches[i] == gpu.Matches[i], "Ordered correspondence or score differs");
                }
            }
        });
        tests.Run("Mixed point and junction descriptors use Metal while preserving CPU matches and rejection counts", () =>
        {
            var random = new Random(724);
            var left = Enumerable.Range(0, 300).Select(_ => new Feature
            {
                Descriptor = Enumerable.Range(0, 128).Select(_ => (float)random.NextDouble() * .1f).ToArray()
            }).ToList();
            var right = left.Select(feature => new Feature { Descriptor = feature.Descriptor.ToArray() }).ToList();
            left.Insert(0, new Feature { Descriptor = new float[19] });
            left.Add(new Feature { Descriptor = [] });
            left.Add(new Feature { Descriptor = [.1f, .2f, .3f] });
            right.Add(new Feature { Descriptor = [.1f, .2f, .3f] });
            for (var index = 0; index < 5; index++)
            {
                var descriptor = Enumerable.Range(0, 64).Select(_ => (float)random.NextDouble() * .1f).ToArray();
                left.Insert(index * 9, new Feature { Descriptor = descriptor });
                right.Insert(index * 7, new Feature { Descriptor = descriptor.ToArray() });
            }

            right.Add(new Feature { Descriptor = right[20].Descriptor.ToArray() });
            right.Add(new Feature { Descriptor = new float[23] });
            foreach (var reversed in new[] { false, true })
            {
                var first = left.ToArray();
                var second = right.ToArray();
                var cpu = DescriptorMatcher.Match<Feature>(first, second, new Settings { ComputeBackend = ComputeBackend.Cpu }, default, reversed);
                using var scope = compute.BeginScope(128L * 1024 * 1024);
                var gpu = DescriptorMatcher.Match<Feature>(first, second, new Settings { ComputeBackend = ComputeBackend.Auto }, default, reversed, compute);
                Check(cpu.Matches.SequenceEqual(gpu.Matches), "Mixed descriptor groups changed ordered correspondences or scores");
                Check(scope.Devices.Length > 0, "Mixed descriptor lengths silently disabled acceleration");
                Check(cpu.Diagnostics.Accepted == gpu.Diagnostics.Accepted, "Accepted count changed");
                Check(cpu.Diagnostics.RejectedAmbiguous == gpu.Diagnostics.RejectedAmbiguous, "Ambiguous count changed");
                Check(cpu.Diagnostics.RejectedNonMutual == gpu.Diagnostics.RejectedNonMutual, "Non-mutual count changed");
                Check(cpu.Diagnostics.RejectedDistance == gpu.Diagnostics.RejectedDistance, "Distance rejection count changed");
            }
        });
        tests.Run("Compute scopes enforce native budgets, restore parents and record GPU use", () =>
        {
            using var outer = compute.BeginScope(1024 * 1024);
            using (var inner = compute.BeginScope(16))
            {
                using var limited = compute.Open(ComputeBackend.Metal, default)!;
                limited.Allocate(0, 16);
                limited.UploadRange<int>(0, 2, [17, 23]);
                var read = new int[4];
                limited.Read<int>(0, read);
                Check(read[2] == 17 && read[3] == 23, "Ranged upload lost its offset");
                try
                {
                    limited.UploadRange<int>(0, 3, [1, 2]);
                    throw new InvalidOperationException("Out-of-bounds upload succeeded");
                }
                catch (ComputeException)
                {
                }

                try
                {
                    limited.Allocate(1, 4);
                    throw new InvalidOperationException("Native budget was exceeded");
                }
                catch (ComputeException)
                {
                }

                Check(compute.MemoryBudgetBytes == 16, "Inner budget was not applied");
            }

            Check(compute.MemoryBudgetBytes == 1024 * 1024, "Parent budget was not restored");
            using (var session = compute.Open(ComputeBackend.Metal, default)!)
            {
                session.Upload<float>(0, new float[128 * 128]);
                session.Upload<float>(1, new float[128 * 128]);
                session.Upload<float>(2, new float[128 * 128]);
                session.Allocate(3, 128 * 128 * 4);
                session.Dispatch(ComputeKernel.DepthFilter, 128 * 128, [128, 128]);
                session.Read<int>(3, new int[128 * 128]);
            }

            Check(outer.Devices.Length == 1, "Artifact scope did not record GPU work");
        });
        tests.Run("Automatic selection falls back atomically when native memory is exhausted", () =>
        {
            var features = Enumerable.Range(0, 260).Select(i => new Feature { Descriptor = [(float)i, .1f, .2f, .3f] }).ToArray();
            var expected = DescriptorMatcher.Match<Feature>(features, features, new Settings { ComputeBackend = ComputeBackend.Cpu }, default, false);
            using var scope = compute.BeginScope(16);
            var actual = DescriptorMatcher.Match<Feature>(features, features, new Settings { ComputeBackend = ComputeBackend.Auto }, default, false, compute);
            Check(expected.Matches.SequenceEqual(actual.Matches), "Automatic fallback changed matches");
            try
            {
                DescriptorMatcher.Match<Feature>(features, features, new Settings { ComputeBackend = ComputeBackend.Metal }, default, false, compute);
                throw new InvalidOperationException("Explicit Metal hid a resource failure");
            }
            catch (ComputeException)
            {
            }
        });
        tests.Run("Compute cancellation releases the session and rejects disposed buffers", () =>
        {
            using var cancellation = new CancellationTokenSource();
            var session = compute.Open(ComputeBackend.Metal, cancellation.Token)!;
            cancellation.Cancel();
            try
            {
                session.Allocate(0, 4);
                throw new InvalidOperationException("Cancelled allocation succeeded");
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                session.Dispose();
            }

            try
            {
                session.Allocate(0, 4);
                throw new InvalidOperationException("Disposed session accepted a buffer");
            }
            catch (ObjectDisposedException)
            {
            }

            using var reopened = compute.Open(ComputeBackend.Metal, default);
            Check(reopened != null, "Session lease was not released");
        });
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
