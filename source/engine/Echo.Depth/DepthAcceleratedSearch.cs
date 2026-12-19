using Echo.Geometry;
using Echo.Models;

namespace Echo.Depth;

internal static class DepthAcceleratedSearch
{
    public static void Resolve(DepthBatchScratch batch, DepthRowScratch scratch, StereoView[] views, V3 centre,
        DepthMap result, DepthAccelerationState acceleration, bool validate, double[] planeDepths, bool refining, CancellationToken cancellation)
    {
        SearchAcceleratedBatch(batch.Local, false, views, centre, result, scratch, acceleration, validate, planeDepths, cancellation);
        scratch.GlobalSearches += batch.Global.Count;
        var missing = SearchAcceleratedBatch(batch.Global, true, views, centre, result, scratch, acceleration, validate, planeDepths, cancellation);
        if (refining)
        {
            scratch.RecoveredSamples += batch.Global.Count - missing;
        }
    }

    private static int SearchAcceleratedBatch(List<DepthSearchSample> samples, bool checkAmbiguity,
        StereoView[] views, V3 centre, DepthMap result, DepthRowScratch scratch, DepthAccelerationState acceleration,
        bool validate, double[] planeDepths, CancellationToken cancellation)
    {
        var rejected = 0;
        if (samples.Count == 0)
        {
            return rejected;
        }

        var acceleratedCosts = scratch.Batch!.Costs;
        var accelerated = CalculateAcceleratedCosts(centre, samples, acceleratedCosts, acceleration, cancellation, checkAmbiguity, out var summarized);
        var planes = samples[0].Hypotheses.Length;
        var stride = summarized ? DepthCostSummary.Stride(planes) : planes;
        for (var index = 0; index < samples.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sample = samples[index];
            bool found;
            double depth;
            double cost;
            if (!accelerated)
            {
                scratch.CpuSearches++;
                found = StereoDepthSearch.SearchDepth(views, centre, sample.Ray, sample.Patch.Span, sample.Norm, sample.Hypotheses.Span,
                    scratch.Costs, checkAmbiguity, cancellation, out depth, out cost);
            }
            else
            {
                var costs = acceleratedCosts.AsSpan(index * stride, stride);
                found = summarized
                    ? StereoDepthSearch.SelectSummary(views, centre, sample.Ray, sample.Hypotheses.Span, costs, out depth, out cost)
                    : StereoDepthSearch.SelectDepth(views, centre, sample.Ray, sample.Hypotheses.Span, costs, checkAmbiguity, out depth, out cost);
                scratch.AcceleratedSearches++;
                if (validate)
                {
                    var cpuFound = StereoDepthSearch.SearchDepth(views, centre, sample.Ray, sample.Patch.Span, sample.Norm, sample.Hypotheses.Span,
                        scratch.Costs, checkAmbiguity, cancellation, out var cpuDepth, out var cpuCost);
                    scratch.CpuSearches++;
                    scratch.ValidatedSearches++;
                    var sameValues = BitConverter.SingleToInt32Bits((float)depth) == BitConverter.SingleToInt32Bits((float)cpuDepth)
                        && BitConverter.SingleToInt32Bits((float)(1 - cost)) == BitConverter.SingleToInt32Bits((float)(1 - cpuCost));
                    if (found == cpuFound && (!found || sameValues))
                    {
                        scratch.MatchedSearches++;
                    }

                    found = cpuFound;
                    depth = cpuDepth;
                    cost = cpuCost;
                }
            }

            if (!found)
            {
                rejected++;
                if (!checkAmbiguity)
                {
                    scratch.Batch.Global.Add(sample with
                    {
                        Hypotheses = planeDepths
                    });
                }

                continue;
            }

            result.Depth[sample.PixelIndex] = (float)depth;
            result.Confidence[sample.PixelIndex] = (float)(1 - cost);
        }

        return rejected;
    }

    private static bool CalculateAcceleratedCosts(V3 centre, List<DepthSearchSample> samples, float[] costs,
        DepthAccelerationState acceleration, CancellationToken cancellation, bool global, out bool summarized)
    {
        summarized = false;
        if (acceleration.Failure != null)
        {
            return false;
        }

        try
        {
            var count = global
                ? acceleration.Session!.CalculateGlobal(centre, samples, costs, cancellation, out summarized)
                : acceleration.Session!.Calculate(centre, samples, costs, cancellation);
            var planes = samples[0].Hypotheses.Length;
            var stride = summarized ? DepthCostSummary.Stride(planes) : planes;
            if (count != checked(samples.Count * stride))
            {
                throw new DepthAccelerationException("Metal returned an invalid cost count.");
            }

            if (summarized)
            {
                DepthCostSummary.Validate(costs.AsSpan(0, count), planes);
            }
            else
            {
                DepthCostValidation.ValidateCosts(costs.AsSpan(0, count));
            }

            return true;
        }
        catch (DepthAccelerationException error)
        {
            acceleration.Fail(error.Message);
            return false;
        }
    }
}
