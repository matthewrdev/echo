using Echo.Models;
using Echo.Geometry;
using Echo.Infrastructure;
using Echo.Matching;

namespace Echo.Tests;

public sealed class GuidedMatchingTests
{
    private readonly IGuidedFeatureMatcher guided;
    private readonly IFileOperations files;

    public GuidedMatchingTests(IGuidedFeatureMatcher guided, IFileOperations files)
    {
        this.guided = guided;
        this.files = files;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Guided seeds require the exact verified inputs and preserve consensus order", () =>
        {
            var seeds = new GuidedSeedCache();
            var left = new Photo { Id = "left", Width = 1000 };
            var right = new Photo { Id = "right", Width = 1000 };
            var pair = new ImagePair { A = left.Id, B = right.Id, Matches = Matches(80) };
            var reference = FundamentalMatrixEstimator.Estimate(pair.Matches, 1, default)!;
            ImagePairVerifier.Verify(left, right, pair, default, seeds: seeds);
            Check(!seeds.TryGet(pair, 2, null, ComputeBackend.Auto, out _), "Threshold change must invalidate the seed");
            Check(!seeds.TryGet(pair, 1, null, ComputeBackend.Cpu, out _), "Implementation change must invalidate the seed");
            pair.Matches[0].Manual = true;
            Check(!seeds.TryGet(pair, 1, null, ComputeBackend.Auto, out _), "Manual ties require independent estimation");
            pair.Matches[0].Manual = false;
            Check(seeds.TryGet(pair, 1, null, ComputeBackend.Auto, out var seed) && seed != null, "Missing matching seed");
            Check(seed!.Matrix.SequenceEqual(reference.Matrix) && seed.Inliers.SequenceEqual(reference.Inliers), "Guided seed changed");
            Check(!seeds.TryGet(pair, 1, null, ComputeBackend.Auto, out _), "An uncached matrix must be fitted again");

            var weak = new ImagePair { A = left.Id, B = right.Id, Matches = Matches(15) };
            ImagePairVerifier.Verify(left, right, weak, default);
            Check(seeds.TryGet(weak, 1, null, ComputeBackend.Auto, out var rejected) && rejected == null, "Weak consensus must skip search");
            weak.Matches[0].A[0]++;
            Check(!seeds.TryGet(weak, 1, null, ComputeBackend.Auto, out _), "Stale certificates cannot reject a pair");
        });
        tests.Run("Epipolar cells conservatively cover exact hits including vertical and boundary lines", () =>
        {
            var random = new Random(617);
            var features = Enumerable.Range(0, 1500).Select(i => new Feature
            {
                X = random.Next(-4, 4000),
                Y = random.Next(-4, 2700)
            }).ToList();
            var spatial = new EpipolarFeatureIndex(features);
            var candidates = new int[features.Count];
            for (var i = 0; i < 100; i++)
            {
                var a = i % 4 == 0 ? 0 : random.NextDouble() - .5;
                var b = i % 4 == 1 ? 0 : random.NextDouble() - .5;
                var c = -a * features[i].X - b * features[i].Y;
                var limit = i % 2 == 0 ? 0 : 3;
                var count = spatial.Candidates(a, b, c, limit, candidates);
                var found = candidates.Take(count).ToHashSet();
                Check(found.Count == count, "A spatial candidate was visited twice");
                for (var j = 0; j < features.Count; j++)
                {
                    var distance = Math.Abs(a * features[j].X + b * features[j].Y + c);
                    Check(distance > limit || found.Contains(j), "Index rejected a point in the epipolar band");
                }
            }
        });

        tests.Run("Robust image geometry recovers limited overlap independently of GPS and focal priors", () =>
        {
            var truth = Matches(60);
            var candidates = new List<Match>(truth);
            var random = new Random(903);
            for (var index = 0; index < 120; index++)
            {
                candidates.Add(new Match { A = [random.Next(1000), random.Next(700)], B = [random.Next(1000), random.Next(700)] });
            }
            // Exact synthetic pixels: use a subpixel tolerance so random outliers
            // passing near a real epipolar line do not count as true correspondences.
            var result = FundamentalMatrixEstimator.Estimate(candidates, .1, default);
            Check(result != null, "Limited overlap must recover a model");
            var correct = 0;
            foreach (var match in result!.Inliers)
            {
                if (truth.Contains(match))
                {
                    correct++;
                }
            }

            Check(correct >= 55 && correct >= result.Inliers.Count * .95, $"Recovered {correct}/{result.Inliers.Count} true matches");
            Check(result.Iterations > 128, "Low overlap must not truncate the search after a tiny early consensus");
            var photos = new Dictionary<string, Photo>
            {
                ["left"] = new Photo { Id = "left", Width = 1000 },
                ["right"] = new Photo { Id = "right", Width = 1000 }
            };
            var pairs = Enumerable.Range(0, 4).Select(_ => new ImagePair
            {
                A = "left",
                B = "right",
                Matches = candidates.Select(match => new Match { A = match.A, B = match.B }).ToList()
            }).ToArray();
            var serial = files.Hash(ImagePairVerifier.VerifyAll(photos, pairs, 1, default));
            var parallel = files.Hash(ImagePairVerifier.VerifyAll(photos, pairs, 4, default));
            Check(serial == parallel, "Parallel geometric verification must preserve pair order, inliers and scores");
            var degenerate = new List<Match>();
            for (var index = 0; index < 40; index++)
            {
                degenerate.Add(new Match { A = [index, index], B = [index * 2, index * 2] });
            }

            Check(FundamentalMatrixEstimator.Estimate(degenerate, 1, default) == null, "Collinear correspondences cannot determine epipolar geometry");
        });
        tests.Run("Guided second pass recovers known correspondences and rejects descriptor aliases off the epipolar line", () =>
        {
            var truth = Matches(80);
            var left = new FeatureSet { ImageId = "left" };
            var right = new FeatureSet { ImageId = "right" };
            var random = new Random(314);
            foreach (var match in truth)
            {
                var descriptor = new float[32];
                double norm = 0;
                for (var index = 0; index < descriptor.Length; index++)
                {
                    descriptor[index] = (float)(random.NextDouble() * 2 - 1);
                    norm += descriptor[index] * descriptor[index];
                }

                for (var index = 0; index < descriptor.Length; index++)
                {
                    descriptor[index] /= (float)Math.Sqrt(norm);
                }

                left.Features.Add(new Feature { X = match.A[0], Y = match.A[1], Descriptor = descriptor });
                right.Features.Add(new Feature { X = match.B[0], Y = match.B[1], Descriptor = descriptor });
                right.Features.Add(new Feature { X = match.B[0] + 35, Y = match.B[1] + 190, Descriptor = descriptor });
            }

            var seed = truth.GetRange(0, 25);
            var inputs = files.Hash(new
            {
                left,
                right,
                seed
            });
            var recovered = guided.Recover(left, right, seed, new Settings(), 1, default);
            Check(recovered != null && recovered.Matches.Count >= 70, $"Second pass should recover at least 70 of 80 real observations; got {recovered?.Matches.Count ?? 0}");
            foreach (var match in recovered!.Matches)
            {
                Check(truth.Exists(candidate => candidate.A[0] == match.A[0] && candidate.B[0] == match.B[0]
                    && candidate.B[1] == match.B[1]), "Guidance must not admit descriptor aliases");
            }

            var cache = new GuidedFeatureCache();
            var expected = files.Hash(recovered);
            var timings = new Dictionary<string, double>();
            var measured = guided.Recover(left, right, seed, new Settings(), 1, default, cache, timings.Add);
            Check(files.Hash(measured!) == expected, "Timing must preserve guided recovery");
            Check(timings.Count == 4 && timings.Values.All(value => value >= 0), "Missing guided phase timings");
            Parallel.For(0, 4, _ =>
            {
                var parallel = guided.Recover(left, right, seed, new Settings(), 1, default, cache);
                Check(files.Hash(parallel!) == expected, "Concurrent recovery must preserve serial correspondences and order");
            });
            Check(files.Hash(new
            {
                left,
                right,
                seed
            }) == inputs, "Recovery must not mutate cached features or shared seed matches");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try
            {
                guided.Recover(left, right, seed, new Settings(), 1, cancelled.Token);
                throw new InvalidOperationException("Cancellation must abort recovery");
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private List<Match> Matches(int count)
    {
        var photo = new Photo { Width = 1000, Height = 700, FocalPixels = 850 };
        var left = new CameraPose();
        var right = new CameraPose { Centre = [1, .2, .05] };
        var random = new Random(623);
        var result = new List<Match>(count);
        for (var index = 0; index < count; index++)
        {
            var point = new V3(random.NextDouble() * 5 - 2, random.NextDouble() * 3 - 1, 6 + random.NextDouble() * 8);
            result.Add(new Match { A = CameraGeometry.Project(photo, left, point)![..2], B = CameraGeometry.Project(photo, right, point)![..2] });
        }

        return result;
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
