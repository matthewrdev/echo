using Echo.Compute;
using System.Collections.Concurrent;
using Echo.Models;

namespace Echo.Geometry;

/// <summary>Retains only the fitted matrices for one run. Inliers come from the validated pair payload.</summary>
public sealed class GuidedSeedCache
{
    private readonly ConcurrentDictionary<string, double[]> matrices = new(StringComparer.Ordinal);

    internal void Store(string fingerprint, FundamentalMatrixEstimate estimate)
    {
        matrices[fingerprint] = estimate.Matrix;
    }

    // A true result with no seed means the verified consensus cannot start a guided search.
    public bool TryGet(ImagePair pair, double threshold, IComputeService? compute, ComputeBackend backend,
        out FundamentalMatrixEstimate? seed)
    {
        seed = null;
        var verification = pair.Verification;
        var compatible = verification?.AlgorithmVersion == 2 && verification.ThresholdPixels == threshold
            && verification.CandidateCount == pair.Matches.Count;
        if (!compatible || EpipolarCompute.CanAccelerate(backend, pair.Matches.Count))
        {
            return false;
        }

        var implementation = backend + ":" + compute?.GetImplementation(ComputeOperation.Alignment);
        var fingerprint = PairVerificationFingerprint.Compute(pair, threshold, implementation);
        if (verification!.Fingerprint != fingerprint)
        {
            return false;
        }

        var count = 0;
        foreach (var match in pair.Matches)
        {
            if (match.Manual || !match.GeometricInlier.HasValue)
            {
                return false;
            }

            if (match.GeometricInlier.Value)
            {
                count++;
            }
        }

        if (count < 20)
        {
            return true;
        }

        if (!matrices.TryRemove(fingerprint, out var matrix))
        {
            return false;
        }

        seed = new FundamentalMatrixEstimate
        {
            Matrix = matrix,
            Inliers = pair.Matches.FindAll(match => match.GeometricInlier == true)
        };
        return true;
    }
}
