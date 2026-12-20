using Echo.Geometry;

namespace Echo.Depth;

internal static class DepthRowSearch
{
    public static void Search(DepthSearchLevel level, int firstRow, int endRow, DepthRowScratch scratch,
        DepthAccelerationState acceleration, bool validate, CancellationToken cancellation)
    {
        var width = level.Reference.Width;
        var height = level.Reference.Height;
        var prior = level.Prior;
        var margin = level.Margin;
        var result = level.Result;
        var batch = scratch.Batch;
        batch?.Reset();
        Span<double> patch = stackalloc double[25];
        var useSupport = (firstRow - margin) % DepthSearchLevel.RowStep != 0;
        for (var y = firstRow; y < endRow; y += DepthSearchLevel.RowStep)
        {
            var rayY = (y - height * .5) / level.Focal;
            for (var x = margin; x < width - margin; x++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (level.SkyMask != null && level.SkyMask[y * width + x])
                {
                    scratch.SkippedSkyPixels++;
                    continue;
                }

                if (useSupport && !DepthSampleFilter.CanContribute(result.Depth, width, y * width + x))
                {
                    scratch.SkippedUnsupportedPixels++;
                    continue;
                }

                var norm = StereoDepthSearch.NormalizePatch(level.Reference.Pixels, width, x, y, patch, level.PatchSpacing);
                if (norm < .0008)
                {
                    continue;
                }

                var count = prior == null ? 0 : DepthHypothesisGenerator.Refine(prior, x, y, width, height,
                    level.Range.Near, level.Range.Far, scratch.Hypotheses);
                var ray = CameraGeometry.Rotate(level.Camera.Rotation, new V3((x - width * .5) / level.Focal, rayY, 1));
                var hypotheses = scratch.Hypotheses[..count];
                if (batch != null)
                {
                    var sample = batch.Sample(y * width + x, ray, norm, patch, hypotheses, level.PlaneDepths);
                    (count > 0 ? batch.Local : batch.Global).Add(sample);
                    continue;
                }

                var selectedDepth = 0.0;
                var best = double.PositiveInfinity;
                scratch.CpuSearches += hypotheses.Length > 0 ? 1 : 0;
                var found = hypotheses.Length > 0 && StereoDepthSearch.SearchDepth(level.Views, level.Centre, ray,
                    patch, norm, hypotheses, scratch.Costs, false, cancellation, out selectedDepth, out best);
                if (!found)
                {
                    // A failed prior still gets a fresh search at this resolution.
                    var window = useSupport ? DepthSampleFilter.SupportWindowStart(result.Depth, width, y * width + x, level.PlaneDepths) : null;
                    scratch.GlobalSearches++;
                    scratch.CpuSearches++;
                    found = StereoDepthSearch.SearchDepth(level.Views, level.Centre, ray, patch, norm,
                        level.PlaneDepths, scratch.Costs, true, cancellation, out selectedDepth, out best, window);
                    if (window.HasValue && best >= DepthSearchSample.AcceptanceThreshold)
                    {
                        scratch.RejectedSupportWindows++;
                    }

                    if (found && prior != null)
                    {
                        scratch.RecoveredSamples++;
                    }
                }

                if (!found)
                {
                    continue;
                }

                result.Depth[y * width + x] = (float)selectedDepth;
                result.Confidence[y * width + x] = (float)(1 - best);
            }
        }

        if (batch != null)
        {
            DepthAcceleratedSearch.Resolve(level, batch, scratch, acceleration, validate, useSupport, cancellation);
        }
    }
}
