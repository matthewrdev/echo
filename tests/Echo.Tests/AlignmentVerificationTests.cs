using Echo.Models;
using Echo.Compute;
using Echo.Geometry;
using Echo.Reconstruction;

namespace Echo.Tests;

public sealed class AlignmentVerificationTests
{
    private readonly IReconstructor reconstructor;
    private readonly IComputeService compute;

    public AlignmentVerificationTests(IReconstructor reconstructor, IComputeService compute)
    {
        this.reconstructor = reconstructor;
        this.compute = compute;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Pair verification preserves the original little-endian fingerprint across buffer boundaries", () =>
        {
            var pair = new ImagePair { A = "left", B = "right" };
            for (var i = 0; i < 301; i++)
            {
                pair.Matches.Add(new Match { A = [i, i + 1], B = [i + 2, i + 3], Score = i * .5, GeometricInlier = true });
            }

            const string expected = "d48a361b03a5ebcd3b132c9c08d82af88ee8e545d286aa5a040984f174ee278c";
            Check(PairVerificationFingerprint.Compute(pair, 1, "Auto:") == expected, "Batched hashing changed verification identity");
        });
        tests.Run("Recovery reuses unchanged CPU certificates across matching and initial alignment", () =>
        {
            RecoveryCertificate(ComputeBackend.Auto, 6000, reuse: true);
            RecoveryCertificate(ComputeBackend.Cpu, 16384, reuse: true);
            RecoveryCertificate(ComputeBackend.Metal, 1023, reuse: true, manualTie: true);
        });
        tests.Run("Recovery preserves CPU reference verification for potentially accelerated pairs", () =>
        {
            RecoveryCertificate(ComputeBackend.Metal, 1024, reuse: false);
            RecoveryCertificate(ComputeBackend.Auto, 16384, reuse: false);
        });
        tests.Run("Rejected matches cannot bias initial cameras or appear in the first point cloud", () =>
        {
            var origin = new GeoPosition { Latitude = -33, Longitude = 150, Altitude = 100 };
            var rightGps = new GeoPosition { Latitude = -33, Longitude = 150.00002, Altitude = 100 };
            var left = new Photo { Id = "left", Width = 1000, Height = 700, FocalPixels = 850, Gps = origin, Attitude = new Attitude() };
            var right = new Photo { Id = "right", Width = 1000, Height = 700, FocalPixels = 850, Gps = rightGps, Attitude = new Attitude() };
            var leftPose = new CameraPose { Rotation = CameraGeometry.AttitudeRotation(left.Attitude) };
            var rightPose = new CameraPose { Rotation = leftPose.Rotation, Centre = CameraGeometry.ToLocal(rightGps, origin).Array };
            var pair = new ImagePair { A = left.Id, B = right.Id };
            var random = new Random(812);
            for (var index = 0; index < 70; index++)
            {
                var point = new V3(random.NextDouble() * 4 - 2, random.NextDouble() * 3 - 1, -8 - random.NextDouble() * 8);
                pair.Matches.Add(new Match { A = CameraGeometry.Project(left, leftPose, point)![..2], B = CameraGeometry.Project(right, rightPose, point)![..2] });
            }

            ImagePairVerifier.Verify(left, right, pair, default);
            var firstVerification = pair.Verification;
            ImagePairVerifier.Verify(left, right, pair, default);
            Check(ReferenceEquals(firstVerification, pair.Verification), "Unchanged verified pairs should reuse their geometry result");
            pair.Matches[0].GeometricInlier = false;
            ImagePairVerifier.Verify(left, right, pair, default);
            Check(!ReferenceEquals(firstVerification, pair.Verification) && pair.Matches[0].GeometricInlier == true,
                "An edited inlier flag must invalidate the result even when candidate count is unchanged");
            firstVerification = pair.Verification;
            var originalPixel = pair.Matches[0].B;
            pair.Matches[0].B = [originalPixel[0] + 100, originalPixel[1] + 80];
            ImagePairVerifier.Verify(left, right, pair, default);
            Check(!ReferenceEquals(firstVerification, pair.Verification) && pair.Matches[0].GeometricInlier == false,
                "Edited coordinates must be geometrically rechecked");
            pair.Matches[0].B = originalPixel;
            ImagePairVerifier.Verify(left, right, pair, default);
            firstVerification = pair.Verification;
            left.Width = 2000;
            ImagePairVerifier.Verify(left, right, pair, default);
            Check(!ReferenceEquals(firstVerification, pair.Verification) && pair.Verification!.ThresholdPixels == 2,
                "A different geometric threshold must invalidate the stamp");
            left.Width = 1000;
            var project = new ProjectData { Images = [left, right] };
            var clean = reconstructor.Align(project, [pair], default);
            var wrong = new List<Match>();
            for (var index = 0; index < 20; index++)
            {
                var source = pair.Matches[index];
                // These aliases pass the old loose 18-pixel triangulation gate.
                var match = new Match { A = source.A, B = [source.B[0] + 15, source.B[1] + 14], GeometricInlier = true };
                wrong.Add(match);
                pair.Matches.Add(match);
            }

            var previews = 0;
            var contaminated = reconstructor.Align(project, [pair], default, preview =>
            {
                previews++;
                foreach (var point in preview.Points)
                {
                    if (wrong.Exists(match => ReferenceEquals(match.B, point.PixelB)))
                    {
                        throw new InvalidOperationException("Rejected alias leaked into initialization preview");
                    }
                }
            });
            Check(previews > 0 && wrong.TrueForAll(match => match.GeometricInlier == false), "All known aliases must be rechecked, even with stale accepted flags");
            Check(clean.Points.Count == contaminated.Points.Count, "Rejected candidates cannot change the initial cloud");
            for (var camera = 0; camera < clean.Cameras.Count; camera++)
            {
                for (var entry = 0; entry < 9; entry++)
                {
                    Check(Math.Abs(clean.Cameras[camera].Rotation[entry] - contaminated.Cameras[camera].Rotation[entry]) < 1e-9, "Rejected candidates biased initial rotation");
                }
            }

            var reduced = new ImagePair { A = left.Id, B = right.Id, Matches = pair.Matches.GetRange(0, 69) };
            var alias = new Match { A = pair.Matches[0].A, B = [pair.Matches[0].B[0] + 40, pair.Matches[0].B[1]] };
            var proposed = new ImagePair { A = left.Id, B = right.Id, Matches = [pair.Matches[69], alias] };
            var recovered = AlignmentRecoveryFilter.Filter(project, clean, [reduced], [proposed], default);
            Check(recovered[0].Matches.Count == 70 && !recovered[0].Matches.Contains(alias),
                "Independent 3D observations must reject same-epipolar-line aliases while admitting a real added match");
            var depleted = new ReconstructionScene { Points = clean.Points.Take(20).ToList() };
            Check(!AlignmentRecoveryEvaluator.Evaluate(clean, depleted).Accepted, "Recovery cannot replace a cloud after losing established observations");
            var expanded = new ReconstructionScene { Points = new List<CloudPoint>(clean.Points) };
            expanded.Points.Add(new CloudPoint { ImageA = left.Id, PixelA = pair.Matches[0].A, ImageB = "third", PixelB = [200, 100] });
            Check(AlignmentRecoveryEvaluator.Evaluate(clean, expanded).Accepted, "Recovery that preserves and expands observations should pass");

            var manual = new Match { A = [100, 100], B = [110, 100], Manual = true };
            var failed = new ImagePair { A = left.Id, B = right.Id, Matches = [wrong[0], manual] };
            var retained = ImagePairVerifier.Verify(left, right, failed, default);
            Check(retained.Matches.Count == 1 && ReferenceEquals(retained.Matches[0], manual), "A failed fit must reject automatic matches while retaining explicit manual ties");
            Check(manual.GeometricInlier == null, "Manual ties must not be mislabeled as geometrically verified");
        });
    }

    private void RecoveryCertificate(ComputeBackend backend, int automaticCount, bool reuse, bool manualTie = false)
    {
        var left = new Photo { Id = "left", Width = 1000, Height = 700, FocalPixels = 850 };
        var right = new Photo { Id = "right", Width = 1000, Height = 700, FocalPixels = 850 };
        var leftPose = new CameraPose();
        var rightPose = new CameraPose { Centre = [1, 0, 0] };
        var pair = new ImagePair { A = left.Id, B = right.Id };
        var random = new Random(812);
        for (var index = 0; index < automaticCount; index++)
        {
            var point = new V3(random.NextDouble() * 4 - 2, random.NextDouble() * 3 - 1, 8 + random.NextDouble() * 8);
            pair.Matches.Add(new Match
            {
                A = CameraGeometry.Project(left, leftPose, point)![..2],
                B = CameraGeometry.Project(right, rightPose, point)![..2]
            });
        }

        if (manualTie)
        {
            pair.Matches.Add(new Match { A = [100, 100], B = [110, 100], Manual = true });
        }

        var project = new ProjectData { Images = [left, right], Settings = new Settings { ComputeBackend = backend } };
        var expected = reuse
            ? ImagePairVerifier.Verify(left, right, pair, default, compute, backend)
            : ImagePairVerifier.Verify(left, right, pair, default);
        Check(expected.Matches.Count == pair.Matches.Count, "Synthetic geometry has a complete, nonempty consensus");
        if (!reuse)
        {
            // Represent a saved accelerated certificate without requiring a GPU in
            // this dispatch/cache test. Its consensus matches the CPU reference, but
            // recovery must still reject its identity at the acceleration threshold.
            var verified = pair.Verification!;
            pair.Verification = new PairVerification
            {
                AlgorithmVersion = verified.AlgorithmVersion,
                ThresholdPixels = verified.ThresholdPixels,
                CandidateCount = verified.CandidateCount,
                InlierCount = verified.InlierCount,
                Fingerprint = PairVerificationFingerprint.Compute(pair, verified.ThresholdPixels,
                    backend + ":" + compute.GetImplementation(ComputeOperation.Alignment))
            };
        }

        var certificate = pair.Verification;
        var photos = new Dictionary<string, Photo> { [left.Id] = left, [right.Id] = right };
        var initial = ImagePairVerifier.VerifyAll(photos, [pair], 1, default, compute, backend);
        Check(ReferenceEquals(certificate, pair.Verification), "Initial alignment reuses the matching implementation certificate");
        Check(initial[0].Matches.SequenceEqual(expected.Matches), "Initial alignment preserves accepted correspondence order");
        var recovered = AlignmentRecoveryFilter.Filter(project, new ReconstructionScene(), [pair], [pair], default, compute: compute);
        Check(ReferenceEquals(certificate, pair.Verification) == reuse,
            "Recovery reuses configured certificates only when that numerical path is necessarily CPU");
        Check(recovered[0].Matches.SequenceEqual(expected.Matches), "Recovery preserves exact CPU consensus and ordering");
        if (!reuse)
        {
            Check(pair.Verification!.Fingerprint == PairVerificationFingerprint.Compute(pair, 1, "Auto:"),
                "Potentially accelerated pairs retain the original CPU recovery certificate identity");
        }

        if (backend == ComputeBackend.Auto && reuse)
        {
            certificate = pair.Verification;
            pair.Matches[0].GeometricInlier = false;
            recovered = AlignmentRecoveryFilter.Filter(project, new ReconstructionScene(), [pair], [pair], default, compute: compute);
            Check(!ReferenceEquals(certificate, pair.Verification) && pair.Matches[0].GeometricInlier == true,
                "An edited flag invalidates recovery's reused certificate and is reverified");
            Check(recovered[0].Matches.SequenceEqual(expected.Matches), "Reverification restores the same valid correspondences");
        }

        certificate = pair.Verification;
        var cancelled = false;
        try
        {
            AlignmentRecoveryFilter.Filter(project, new ReconstructionScene(), [pair], [pair], new CancellationToken(true), compute: compute);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        Check(cancelled && ReferenceEquals(certificate, pair.Verification), "Cancellation is honored before reusing or replacing a certificate");
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
