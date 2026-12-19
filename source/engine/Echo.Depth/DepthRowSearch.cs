using Echo.Geometry;
using Echo.Models;

namespace Echo.Depth;

internal static class DepthRowSearch
{
    public static void Search(int firstRow, int endRow, float[] gray, int width, int height, int patchSpacing, double focal,
        CameraPose camera, V3 centre, StereoView[] views, DepthMap? prior, double near, double far,
        double[] planeDepths, DepthRowScratch scratch, DepthMap result, DepthAccelerationState acceleration,
        bool[]? skyMask, bool validate, CancellationToken cancellation)
    {
        var batch = scratch.Batch;
        batch?.Reset();
        Span<double> patch = stackalloc double[25];
        var margin = 2 * patchSpacing + 1;
        for (var y = firstRow; y < endRow; y++)
        {
            var rayY = (y - height * .5) / focal;
            for (var x = margin; x < width - margin; x++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (skyMask != null && skyMask[y * width + x])
                {
                    scratch.SkippedSkyPixels++;
                    continue;
                }

                var norm = StereoDepthSearch.NormalizePatch(gray, width, x, y, patch, patchSpacing);
                if (norm < .0008)
                {
                    continue;
                }

                var count = prior == null ? 0 : DepthHypothesisGenerator.Refine(prior, x, y, width, height, near, far, scratch.Hypotheses);
                var ray = CameraGeometry.Rotate(camera.Rotation, new V3((x - width * .5) / focal, rayY, 1));
                var hypotheses = scratch.Hypotheses[..count];
                if (batch != null)
                {
                    var sample = batch.Sample(y * width + x, ray, norm, patch, hypotheses, planeDepths);
                    (count > 0 ? batch.Local : batch.Global).Add(sample);
                    continue;
                }

                var selectedDepth = 0.0;
                var best = double.PositiveInfinity;
                scratch.CpuSearches += hypotheses.Length > 0 ? 1 : 0;
                var found = hypotheses.Length > 0 && StereoDepthSearch.SearchDepth(views, centre, ray,
                    patch, norm, hypotheses, scratch.Costs, false, cancellation, out selectedDepth, out best);
                if (!found)
                {
                    // A missing or rejected coarse estimate is not evidence of an empty
                    // surface. Search the full interval again with this level's image detail.
                    scratch.GlobalSearches++;
                    scratch.CpuSearches++;
                    found = StereoDepthSearch.SearchDepth(views, centre, ray, patch, norm,
                        planeDepths, scratch.Costs, true, cancellation, out selectedDepth, out best);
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
            DepthAcceleratedSearch.Resolve(batch, scratch, views, centre, result, acceleration, validate, planeDepths, prior != null, cancellation);
        }
    }
}
