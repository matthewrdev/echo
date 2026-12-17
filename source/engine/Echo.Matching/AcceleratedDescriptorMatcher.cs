using System.Buffers;
using Echo.Compute;
using Echo.Models;

namespace Echo.Matching;

internal static class AcceleratedDescriptorMatcher
{
    public static DescriptorMatches? TryMatch<T>(ReadOnlySpan<T> left, ReadOnlySpan<T> right, Settings settings,
        bool reverse, IComputeService? compute, CancellationToken cancellation, ReadOnlySpan<float> lines = default, ReadOnlySpan<float> pixels = default) where T : IFeatureDescriptor
    {
        var tooFewDescriptors = left.Length < 2 || right.Length < 2;
        if (compute == null || tooFewDescriptors)
        {
            return null;
        }

        if (settings.ComputeBackend != ComputeBackend.Metal && (long)left.Length * right.Length < 65536)
        {
            return null;
        }

        var length = left[0].DescriptorData.Span.Length;
        if (length == 0 || length > 1024)
        {
            return null;
        }

        foreach (var feature in left)
        {
            if (feature.DescriptorData.Span.Length != length)
            {
                return null;
            }
        }

        foreach (var feature in right)
        {
            if (feature.DescriptorData.Span.Length != length)
            {
                return null;
            }
        }

        var fixedBytes = ((long)left.Length + right.Length) * length * sizeof(float)
            + (long)left.Length * 32 + (long)right.Length * 16
            + (lines.Length + (long)pixels.Length) * sizeof(float) + 4096;
        var rightTiles = 1 + (right.Length - 1) / 16;
        var batch = new DescriptorBatchPlan(left.Length, right.Length, fixedBytes, compute.MemoryBudgetBytes,
            compute.MaximumBufferBytes, compute.MatchingConcurrency);
        var largestInput = (long)Math.Max(left.Length, right.Length) * Math.Max(4, length) * sizeof(float);
        if (batch.Rows == 0 || largestInput > compute.MaximumBufferBytes)
        {
            if (settings.ComputeBackend == ComputeBackend.Metal)
            {
                throw new ComputeException("A descriptor tile row exceeds the Metal buffer or session budget.");
            }

            return null;
        }

        var rows = batch.Rows;
        var workingBytes = batch.WorkingBytes;
        if (!compute.CanAllocate(workingBytes, settings.ComputeBackend))
        {
            return null;
        }

        using var session = compute.OpenForMatching(settings.ComputeBackend, workingBytes, cancellation);
        if (session == null)
        {
            return null;
        }

        var leftPacked = ContiguousDescriptors.Find(left, length);
        var rightPacked = ContiguousDescriptors.Find(right, length);
        var packed = leftPacked.IsEmpty || rightPacked.IsEmpty
            ? ArrayPool<float>.Shared.Rent(checked(Math.Max(left.Length, right.Length) * length)) : null;
        var minima = ArrayPool<float>.Shared.Rent(checked(left.Length * 4 + right.Length * 2));
        try
        {
            Upload(session, 0, left, length, leftPacked, packed);
            Upload(session, 1, right, length, rightPacked, packed);
            var guided = !lines.IsEmpty;
            session.Upload<float>(5, guided ? lines : [0, 0, 0, 0]);
            session.Upload<float>(6, guided ? pixels : [0, 0]);
            var tileCount = checked((rows + 15) / 16 * rightTiles);
            session.Allocate(2, checked(tileCount * 16 * 16));
            session.Allocate(7, checked(tileCount * 16 * 8));
            session.Allocate(3, checked(left.Length * 4 * sizeof(float)));
            session.Allocate(4, checked(right.Length * 2 * sizeof(float)));
            Span<int> parameters = stackalloc int[] { left.Length, right.Length, length, reverse ? 1 : 0, 0, 0, guided ? 1 : 0 };
            compute.Resources?.Measure("Descriptor row capacity", rows, "rows");
            compute.Resources?.Measure("Descriptor batches per pair", 1 + (left.Length - 1) / rows, "batches");
            for (var first = 0; first < left.Length; first += rows)
            {
                cancellation.ThrowIfCancellationRequested();
                var count = Math.Min(rows, left.Length - first);
                parameters[4] = first;
                parameters[5] = count;
                var pointTiles = !guided && !reverse && length == 128;
                if (pointTiles)
                {
                    // One group computes up to four adjacent 16x16 tiles. The
                    // reduction passes consume the same ordered partial minima.
                    session.Dispatch(ComputeKernel.PointDescriptorTiles,
                        checked((count + 31) / 32 * ((rightTiles + 1) / 2) * 256), parameters);
                }
                else
                {
                    var kernel = guided && !reverse ? ComputeKernel.GuidedDescriptorTiles : ComputeKernel.DescriptorTiles;
                    session.Dispatch(kernel, checked((count + 15) / 16 * rightTiles * 256), parameters);
                }

                session.Dispatch(ComputeKernel.DescriptorTileLeft, count, parameters);
                session.Dispatch(ComputeKernel.DescriptorTileRight, right.Length, parameters);
                // Submit before the generic safety drain. Two queued submissions retain
                // bounded memory/cancellation latency while the CPU encodes the next block.
                if ((first / rows + 1) % 8 == 0 && session is IComputeStreamingSession { SupportsStreaming: true } streaming)
                {
                    streaming.Submit();
                }
            }

            var leftBest = minima.AsSpan(0, left.Length * 4);
            var rightBest = minima.AsSpan(leftBest.Length, right.Length * 2);
            session.Read<float>(3, leftBest);
            session.Read<float>(4, rightBest);
            var diagnostics = new MatchingDiagnostics
            {
                FeaturesA = left.Length,
                FeaturesB = right.Length,
                RatioThreshold = settings.MatchRatioThreshold,
                DistanceThreshold = settings.MatchDistanceThreshold
            };
            var result = new DescriptorMatches([], diagnostics);
            for (var a = 0; a < left.Length; a++)
            {
                if (!float.IsFinite(leftBest[a * 4]))
                {
                    diagnostics.RejectedAmbiguous++;
                    continue;
                }

                var b = (int)leftBest[a * 4 + 1];
                if ((int)rightBest[b * 2 + 1] != a)
                {
                    diagnostics.RejectedNonMutual++;
                    continue;
                }
                // Preserve double-precision scores and threshold decisions for the
                // selected neighbours. Ranking uses compensated float arithmetic.
                var best = Distance(left[a].DescriptorData.Span, right[b].DescriptorData.Span, reverse);
                var second = float.IsFinite(leftBest[a * 4 + 2])
                    ? Distance(left[a].DescriptorData.Span, right[(int)leftBest[a * 4 + 3]].DescriptorData.Span, reverse) : double.PositiveInfinity;
                var weakSingleCandidate = guided && !double.IsFinite(second) && best > settings.MatchDistanceThreshold * .25;
                if (weakSingleCandidate)
                {
                    diagnostics.RejectedAmbiguous++;
                    continue;
                }

                if (best >= second * settings.MatchRatioThreshold)
                {
                    diagnostics.RejectedAmbiguous++;
                    continue;
                }

                if (best > settings.MatchDistanceThreshold)
                {
                    diagnostics.RejectedDistance++;
                    continue;
                }

                diagnostics.Accepted++;
                result.Matches.Add(new DescriptorCorrespondence(a, b, best));
            }

            return result;
        }
        catch (ComputeException) when (settings.ComputeBackend == ComputeBackend.Auto)
        {
            return null;
        }
        finally
        {
            if (packed != null)
            {
                ArrayPool<float>.Shared.Return(packed);
            }

            ArrayPool<float>.Shared.Return(minima);
        }
    }

    private static void Upload<T>(IComputeSession session, int slot, ReadOnlySpan<T> features, int length,
        ReadOnlyMemory<float> contiguous, float[]? packed) where T : IFeatureDescriptor
    {
        if (!contiguous.IsEmpty)
        {
            session.UploadDescriptor(slot, contiguous);
            return;
        }

        for (var index = 0; index < features.Length; index++)
        {
            features[index].DescriptorData.Span.CopyTo(packed.AsSpan(index * length, length));
        }

        session.Upload<float>(slot, packed.AsSpan(0, checked(features.Length * length)));
    }

    private static double Distance(ReadOnlySpan<float> left, ReadOnlySpan<float> right, bool reverse)
    {
        double sum = 0;
        double reversed = 0;
        for (var i = 0; i < left.Length; i++)
        {
            var difference = left[i] - right[i];
            sum += difference * difference;
            if (reverse)
            {
                difference = left[i] - right[right.Length - i - 1];
                reversed += difference * difference;
            }
        }

        return reverse ? Math.Min(sum, reversed) : sum;
    }
}
