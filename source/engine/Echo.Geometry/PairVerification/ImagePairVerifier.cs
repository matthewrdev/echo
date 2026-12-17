using Echo.Models;
using Echo.Compute;
using System.Runtime.ExceptionServices;

namespace Echo.Geometry;

/// <summary>Filters image correspondences against robustly estimated epipolar geometry.</summary>
public static class ImagePairVerifier
{
    public static List<ImagePair> VerifyAll(IReadOnlyDictionary<string, Photo> photos, IReadOnlyList<ImagePair> pairs,
        int workers, CancellationToken cancellation, IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto, IWorkPacing? pacing = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workers, 1);
        var verified = new ImagePair?[pairs.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = pacing?.LimitWorkers(workers) ?? workers, CancellationToken = cancellation };
        try
        {
            Parallel.For(0, pairs.Count, options, index =>
            {
                pacing?.Checkpoint(cancellation);
                var pair = pairs[index];
                if (photos.TryGetValue(pair.A, out var left) && photos.TryGetValue(pair.B, out var right))
                {
                    verified[index] = Verify(left, right, pair, cancellation, compute, backend);
                }
            });
        }
        catch (AggregateException error)
        {
            cancellation.ThrowIfCancellationRequested();
            ExceptionDispatchInfo.Capture(error.GetBaseException()).Throw();
            throw;
        }

        var result = new List<ImagePair>(pairs.Count);
        foreach (var pair in verified)
        {
            if (pair != null)
            {
                result.Add(pair);
            }
        }

        return result;
    }

    public static ImagePair VerifyCpu(Photo leftPhoto, Photo rightPhoto, ImagePair candidates, CancellationToken cancellation,
        IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto)
    {
        cancellation.ThrowIfCancellationRequested();
        var automaticCount = candidates.Matches.Count(match => !match.Manual);
        if (compute != null && !EpipolarCompute.CanAccelerate(backend, automaticCount))
        {
            // Matching and initial alignment stamp the configured implementation even
            // when this pair is too small to accelerate. Keep that identity to reuse
            // their exact CPU result, while still checking the full fingerprint.
            return Verify(leftPhoto, rightPhoto, candidates, cancellation, compute, backend);
        }

        // Recovery historically uses CPU verification. Potentially accelerated
        // certificates cannot replace that reference result without equivalence proof.
        return Verify(leftPhoto, rightPhoto, candidates, cancellation);
    }

    public static ImagePair Verify(Photo leftPhoto, Photo rightPhoto, ImagePair candidates, CancellationToken cancellation, IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto, GuidedSeedCache? seeds = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var threshold = Math.Max(leftPhoto.Width, rightPhoto.Width) / 1000.0;
        var implementation = backend + ":" + compute?.GetImplementation(ComputeOperation.Alignment);
        var verification = candidates.Verification;
        var reusable = verification?.AlgorithmVersion == 2 && verification.ThresholdPixels == threshold
            && verification.Fingerprint == PairVerificationFingerprint.Compute(candidates, threshold, implementation);
        if (reusable)
        {
            return new ImagePair
            {
                A = candidates.A,
                B = candidates.B,
                Matches = candidates.Matches.Where(match => match.Manual || match.GeometricInlier == true).ToList()
            };
        }

        var automatic = new List<Match>(candidates.Matches.Count);
        foreach (var match in candidates.Matches)
        {
            if (!match.Manual)
            {
                automatic.Add(match);
            }
        }

        var estimate = FundamentalMatrixEstimator.Estimate(automatic, threshold, cancellation, compute, backend);
        var inliers = estimate == null ? new HashSet<Match>() : new HashSet<Match>(estimate.Inliers);
        var verified = new ImagePair { A = candidates.A, B = candidates.B };
        foreach (var match in candidates.Matches)
        {
            // Manual constraints are explicit user input, not evidence of a successful geometric fit.
            match.GeometricInlier = match.Manual ? null : inliers.Contains(match);
            if (match.Manual || match.GeometricInlier == true)
            {
                verified.Matches.Add(match);
            }
        }

        candidates.Verification = new PairVerification
        {
            AlgorithmVersion = 2,
            ThresholdPixels = threshold,
            CandidateCount = automatic.Count,
            InlierCount = inliers.Count,
            Fingerprint = PairVerificationFingerprint.Compute(candidates, threshold, implementation)
        };

        var automaticOnly = automatic.Count == candidates.Matches.Count;
        if (automaticOnly && estimate is { Inliers.Count: >= 20 })
        {
            seeds?.Store(candidates.Verification.Fingerprint, estimate);
        }

        return verified;
    }
}
