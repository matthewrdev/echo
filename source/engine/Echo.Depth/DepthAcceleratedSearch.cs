using Echo.Geometry;

namespace Echo.Depth;

internal static class DepthAcceleratedSearch
{
    public static void Resolve(DepthSearchLevel level, DepthBatchScratch batch, DepthRowScratch scratch,
        DepthAccelerationState acceleration, bool validate, bool useSupport, CancellationToken cancellation)
    {
        SearchAcceleratedBatch(level, batch.Local, false, scratch, acceleration, validate, cancellation);
        if (useSupport)
        {
            for (var i = 0; i < batch.Global.Count; i++)
            {
                var sample = batch.Global[i];
                var window = DepthSampleFilter.SupportWindowStart(level.Result.Depth, level.Result.Width, sample.PixelIndex, level.PlaneDepths);
                if (window.HasValue)
                {
                    batch.Global[i] = sample with
                    {
                        SupportWindowStart = window
                    };
                }
            }
        }

        scratch.GlobalSearches += batch.Global.Count;
        var missing = SearchAcceleratedBatch(level, batch.Global, true, scratch, acceleration, validate, cancellation);
        if (level.Prior != null)
        {
            scratch.RecoveredSamples += batch.Global.Count - missing;
        }
    }

    private static int SearchAcceleratedBatch(DepthSearchLevel level, List<DepthSearchSample> samples, bool checkAmbiguity,
        DepthRowScratch scratch, DepthAccelerationState acceleration, bool validate, CancellationToken cancellation)
    {
        var views = level.Views;
        var centre = level.Centre;
        var result = level.Result;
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
                    scratch.Costs, checkAmbiguity, cancellation, out depth, out cost, sample.SupportWindowStart);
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
                        scratch.Costs, checkAmbiguity, cancellation, out var cpuDepth, out var cpuCost, sample.SupportWindowStart);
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
                if (sample.SupportWindowStart.HasValue && cost >= DepthSearchSample.AcceptanceThreshold)
                {
                    scratch.RejectedSupportWindows++;
                }

                if (!checkAmbiguity)
                {
                    scratch.Batch.Global.Add(sample with
                    {
                        Hypotheses = level.PlaneDepths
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
