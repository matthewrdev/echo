using System.Buffers;
using System.Numerics;
using Echo.Models;
using Echo.Compute;

namespace Echo.Matching;

public static class DescriptorMatcher
{
    /// <summary>Finds mutual nearest descriptors that pass ratio and distance gates, using an available compute backend.</summary>
    /// <remarks>Both gates operate on squared Euclidean distances; the configured ratio is applied directly to squared distances.</remarks>
    /// <seealso href="https://www.cs.ubc.ca/~lowe/papers/ijcv04.pdf">Lowe (2004), SIFT</seealso>
    public static DescriptorMatches Match<T>(ReadOnlySpan<T> leftFeatures, ReadOnlySpan<T> rightFeatures, Settings settings, CancellationToken cancellation, bool allowReversedDescriptor = false, IComputeService? compute = null) where T : IFeatureDescriptor
    {
        var partitioned = PartitionedDescriptorMatcher.TryMatch(leftFeatures, rightFeatures, settings, allowReversedDescriptor, compute, cancellation);
        if (partitioned != null)
        {
            return partitioned;
        }

        var accelerated = AcceleratedDescriptorMatcher.TryMatch(leftFeatures, rightFeatures, settings, allowReversedDescriptor, compute, cancellation);
        if (accelerated != null)
        {
            return accelerated;
        }

        return MatchCpu(leftFeatures, rightFeatures, settings, cancellation, allowReversedDescriptor);
    }

    internal static DescriptorMatches MatchCpu<T>(ReadOnlySpan<T> leftFeatures, ReadOnlySpan<T> rightFeatures, Settings settings,
        CancellationToken cancellation, bool allowReversedDescriptor, bool requireMultipleFeatures = true) where T : IFeatureDescriptor
    {
        var diagnostics = new MatchingDiagnostics
        {
            FeaturesA = leftFeatures.Length,
            FeaturesB = rightFeatures.Length,
            RatioThreshold = settings.MatchRatioThreshold,
            DistanceThreshold = settings.MatchDistanceThreshold
        };
        var result = new DescriptorMatches([], diagnostics);
        var minimumFeatures = requireMultipleFeatures ? 2 : 1;
        if (leftFeatures.Length < minimumFeatures || rightFeatures.Length < minimumFeatures)
        {
            diagnostics.RejectedAmbiguous = leftFeatures.Length;
            return result;
        }

        using var packed = DescriptorPacking.TryPack(rightFeatures, leftFeatures.Length);
        Span<double> lanes = stackalloc double[Vector<float>.Count];
        var numbers = ArrayPool<double>.Shared.Rent(rightFeatures.Length + leftFeatures.Length * 2);
        var indices = ArrayPool<int>.Shared.Rent(rightFeatures.Length + leftFeatures.Length);
        try
        {
            var rightBestDistances = numbers.AsSpan(0, rightFeatures.Length);
            rightBestDistances.Fill(double.PositiveInfinity);
            var leftBestDistances = numbers.AsSpan(rightFeatures.Length, leftFeatures.Length);
            var leftSecondBestDistances = numbers.AsSpan(rightFeatures.Length + leftFeatures.Length, leftFeatures.Length);
            var rightToLeftIndices = indices.AsSpan(0, rightFeatures.Length);
            var leftToRightIndices = indices.AsSpan(rightFeatures.Length, leftFeatures.Length);
            rightToLeftIndices.Clear();
            leftToRightIndices.Clear();
            for (var leftIndex = 0; leftIndex < leftFeatures.Length; leftIndex++)
            {
                cancellation.ThrowIfCancellationRequested();
                var leftDescriptor = leftFeatures[leftIndex].DescriptorData.Span;
                var bestDistance = double.PositiveInfinity;
                var secondBestDistance = bestDistance;
                for (var rightIndex = 0; rightIndex < rightFeatures.Length; rightIndex++)
                {
                    double distance;
                    if (packed != null && packed.Contains(rightIndex, leftDescriptor.Length))
                    {
                        var lane = rightIndex % lanes.Length;
                        if (lane == 0)
                        {
                            packed.Distances(leftDescriptor, rightIndex, allowReversedDescriptor, lanes);
                        }

                        distance = lanes[lane];
                    }
                    else
                    {
                        var rightDescriptor = rightFeatures[rightIndex].DescriptorData.Span;
                        distance = Distance(leftDescriptor, rightDescriptor, false);
                        if (allowReversedDescriptor)
                        {
                            distance = Math.Min(distance, Distance(leftDescriptor, rightDescriptor, true));
                        }
                    }

                    if (distance < rightBestDistances[rightIndex])
                    {
                        rightBestDistances[rightIndex] = distance;
                        rightToLeftIndices[rightIndex] = leftIndex;
                    }

                    if (distance < bestDistance)
                    {
                        secondBestDistance = bestDistance;
                        bestDistance = distance;
                        leftToRightIndices[leftIndex] = rightIndex;
                    }
                    else if (distance < secondBestDistance)
                    {
                        secondBestDistance = distance;
                    }
                }

                leftBestDistances[leftIndex] = bestDistance;
                leftSecondBestDistances[leftIndex] = secondBestDistance;
            }

            for (var leftIndex = 0; leftIndex < leftFeatures.Length; leftIndex++)
            {
                if (rightToLeftIndices[leftToRightIndices[leftIndex]] != leftIndex)
                {
                    diagnostics.RejectedNonMutual++;
                    continue;
                }

                if (leftBestDistances[leftIndex] >= leftSecondBestDistances[leftIndex] * settings.MatchRatioThreshold)
                {
                    diagnostics.RejectedAmbiguous++;
                    continue;
                }

                if (leftBestDistances[leftIndex] > settings.MatchDistanceThreshold)
                {
                    diagnostics.RejectedDistance++;
                    continue;
                }

                diagnostics.Accepted++;

                result.Matches.Add(new DescriptorCorrespondence(leftIndex, leftToRightIndices[leftIndex], leftBestDistances[leftIndex]));
            }

            return result;
        }
        finally
        {
            ArrayPool<double>.Shared.Return(numbers);
            ArrayPool<int>.Shared.Return(indices);
        }
    }

    /// <summary>Returns squared Euclidean distance, or positive infinity for empty or unequal-length descriptors.</summary>
    /// <remarks>Float differences and products are accumulated in double precision; optional reversal supports line descriptors.</remarks>
    internal static double Distance(ReadOnlySpan<float> leftDescriptor, ReadOnlySpan<float> rightDescriptor, bool reverseRightDescriptor)
    {
        if (leftDescriptor.Length == 0 || leftDescriptor.Length != rightDescriptor.Length)
        {
            return double.PositiveInfinity;
        }

        double distance = 0;
        if (reverseRightDescriptor)
        {
            for (var i = 0; i < leftDescriptor.Length; i++)
            {
                var difference = leftDescriptor[i] - rightDescriptor[rightDescriptor.Length - 1 - i];
                distance += difference * difference;
            }
        }
        else
        {
            var index = 0;
            if (Vector.IsHardwareAccelerated)
            {
                for (; index <= leftDescriptor.Length - Vector<float>.Count; index += Vector<float>.Count)
                {
                    var difference = new Vector<float>(leftDescriptor.Slice(index)) - new Vector<float>(rightDescriptor.Slice(index));
                    var squares = difference * difference;
                    // Keep the original double accumulation order, including threshold ties.
                    for (var lane = 0; lane < Vector<float>.Count; lane++)
                    {
                        distance += squares[lane];
                    }
                }
            }

            for (var i = index; i < leftDescriptor.Length; i++)
            {
                var difference = leftDescriptor[i] - rightDescriptor[i];
                distance += difference * difference;
            }
        }

        return distance;
    }

}
