using System.Numerics;
using System.Runtime.Intrinsics;
using Echo.Geometry;
using Echo.Imaging;
using Echo.Models;

namespace Echo.Depth;

internal static class StereoDepthSearch
{
    internal static bool SearchDepth(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> patch,
        double norm, ReadOnlySpan<double> hypotheses, Span<double> costBuffer, bool checkAmbiguity,
        CancellationToken cancellation, out double selectedDepth, out double best, int? supportWindowStart = null)
    {
        selectedDepth = 0;
        best = double.PositiveInfinity;
        var costs = costBuffer[..hypotheses.Length];
        if (supportWindowStart is int start)
        {
            var end = start + DepthSearchSample.SupportWindowSize;
            Score(views, centre, ray, patch, norm, hypotheses[start..end], costs[start..end], cancellation);
            if (!HasMatch(costs[start..end]))
            {
                return false;
            }

            // A better or ambiguous match anywhere on the ray must still
            // be considered. Keep the scores already computed in the window.
            Score(views, centre, ray, patch, norm, hypotheses[..start], costs[..start], cancellation);
            Score(views, centre, ray, patch, norm, hypotheses[end..], costs[end..], cancellation);
        }
        else
        {
            Score(views, centre, ray, patch, norm, hypotheses, costs, cancellation);
        }

        var bestPlane = -1;
        for (var plane = 0; plane < costs.Length; plane++)
        {
            if (costs[plane] < best)
            {
                best = costs[plane];
                bestPlane = plane;
            }
        }

        return AcceptDepth(views, centre, ray, hypotheses, new DepthCostValues(costs), checkAmbiguity, bestPlane, best, out selectedDepth);
    }

    private static bool HasMatch(ReadOnlySpan<double> costs)
    {
        foreach (var cost in costs)
        {
            if (cost < DepthSearchSample.AcceptanceThreshold)
            {
                return true;
            }
        }

        return false;
    }

    private static void Score(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> patch,
        double norm, ReadOnlySpan<double> hypotheses, Span<double> costs, CancellationToken cancellation)
    {
        for (var plane = 0; plane < hypotheses.Length; plane++)
        {
            if ((plane & 31) == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            var depth = hypotheses[plane];
            if (Vector128.IsHardwareAccelerated && plane + 1 < hypotheses.Length)
            {
                var pair = StereoCostBatch.Calculate(views, centre, ray, depth, hypotheses[plane + 1], patch, norm);
                costs[plane] = pair.First;
                costs[plane + 1] = pair.Second;
                plane++;
            }
            else
            {
                costs[plane] = CalculateCost(views, centre + ray * depth, depth, patch, norm);
            }
        }
    }

    internal static bool SelectDepth(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> hypotheses,
        ReadOnlySpan<float> values, bool checkAmbiguity, out double selectedDepth, out double best)
    {
        var costs = new DepthCostValues(values);
        // Costs are validated before selection. Find the first occurrence to
        // preserve the original strict tie rule and the sign of the chosen zero.
        var minimum = new Vector<float>(float.PositiveInfinity);
        var plane = 0;
        for (; plane <= values.Length - Vector<float>.Count; plane += Vector<float>.Count)
        {
            minimum = Vector.Min(minimum, new Vector<float>(values[plane..]));
        }

        var lowest = float.PositiveInfinity;
        for (var lane = 0; lane < Vector<float>.Count; lane++)
        {
            lowest = Math.Min(lowest, minimum[lane]);
        }

        for (; plane < values.Length; plane++)
        {
            lowest = Math.Min(lowest, values[plane]);
        }

        var bestPlane = float.IsPositiveInfinity(lowest) ? -1 : values.IndexOf(lowest);
        best = bestPlane < 0 ? double.PositiveInfinity : values[bestPlane];

        return AcceptDepth(views, centre, ray, hypotheses, costs, checkAmbiguity, bestPlane, best, out selectedDepth);
    }

    internal static bool SelectSummary(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> hypotheses,
        ReadOnlySpan<float> summary, out double selectedDepth, out double best)
    {
        selectedDepth = 0;
        best = summary[2];
        if (best >= DepthSearchSample.AcceptanceThreshold)
        {
            return false;
        }

        var winner = BitConverter.SingleToInt32Bits(summary[0]);
        for (var index = 4; index < summary.Length; index++)
        {
            var mask = BitConverter.SingleToUInt32Bits(summary[index]);
            while (mask != 0)
            {
                var plane = (index - 4) * 32 + BitOperations.TrailingZeroCount(mask);
                if (DistinctProjection(views, centre, ray, hypotheses[winner], hypotheses[plane]))
                {
                    return false;
                }

                mask &= mask - 1;
            }
        }

        selectedDepth = InterpolateNeighbours(hypotheses, winner, best, summary[1], summary[3]);
        return true;
    }

    private static bool AcceptDepth(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, ReadOnlySpan<double> hypotheses,
        DepthCostValues costs, bool checkAmbiguity, int bestPlane, double best, out double selectedDepth)
    {
        selectedDepth = 0;
        if (bestPlane < 0 || best >= DepthSearchSample.AcceptanceThreshold)
        {
            return false;
        }

        if (checkAmbiguity)
        {
            for (var plane = 0; plane < costs.Length; plane++)
            {
                var competingCost = plane != bestPlane && costs[plane] - best < .015;
                if (competingCost && DistinctProjection(views, centre, ray, hypotheses[bestPlane], hypotheses[plane]))
                {
                    return false;
                }
            }
        }

        selectedDepth = InterpolateDepth(hypotheses, costs, bestPlane, best);
        return true;
    }

    private static bool DistinctProjection(ReadOnlySpan<StereoView> views, V3 centre, V3 ray, double firstDepth, double secondDepth)
    {
        var firstPoint = centre + ray * firstDepth;
        var secondPoint = centre + ray * secondDepth;
        foreach (var view in views)
        {
            var first = CameraGeometry.Rotate(view.WorldToCamera, firstPoint - view.Centre);
            var second = CameraGeometry.Rotate(view.WorldToCamera, secondPoint - view.Centre);
            if (first.Z <= 0 || second.Z <= 0)
            {
                continue;
            }

            var dx = view.Focal * (first.X / first.Z - second.X / second.Z);
            var dy = view.Focal * (first.Y / first.Z - second.Y / second.Z);
            // Nearby samples of the same photometric minimum are not competing
            // surfaces. Compare hypotheses separated by at least one image pixel,
            // rather than by a fixed number of inverse-depth array entries.
            if (dx * dx + dy * dy >= 1)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Writes a mean-centred 5-by-5 reference patch and returns its squared norm.</summary>
    internal static double NormalizePatch(float[] gray, int width, int x, int y, Span<double> patch, int spacing = 1)
    {
        var n = 0;
        double mean = 0;
        for (var dy = -2; dy <= 2; dy++)
        {
            var row = (y + dy * spacing) * width;
            for (var dx = -2; dx <= 2; dx++)
            {
                patch[n] = gray[row + x + dx * spacing];
                mean += patch[n++];
            }
        }

        mean /= 25;
        double norm = 0;
        for (var i = 0; i < 25; i++)
        {
            patch[i] -= mean;
            norm += patch[i] * patch[i];
        }

        return norm;
    }

    /// <summary>Scores warped depth patches with one minus zero-mean normalized cross-correlation.</summary>
    /// <remarks>Combines the two best valid views when available; unsupported hypotheses return positive infinity.</remarks>
    /// <seealso href="https://scribblethink.org/Work/nvisionInterface/nip.html">Lewis (1995), normalized cross-correlation definition, equation (2)</seealso>
    private static double CalculateCost(ReadOnlySpan<StereoView> views, V3 world, double depth, ReadOnlySpan<double> patch, double norm)
    {
        var firstView = double.PositiveInfinity;
        var secondView = firstView;
        var count = 0;
        Span<V3> columns = stackalloc V3[5];
        foreach (var view in views)
        {
            var p = CameraGeometry.Rotate(view.WorldToCamera, world - view.Centre);
            if (p.Z <= 0)
            {
                continue;
            }

            double sum = 0;
            double squared = 0;
            double dot = 0;
            var n = 0;
            var valid = true;
            var focal = view.Focal;
            var halfWidth = view.Width * .5;
            var halfHeight = view.Height * .5;
            var sampler = new GrayscaleSampler(view.Gray, view.Width, view.Height);
            for (var column = 0; column < columns.Length; column++)
            {
                columns[column] = p + view.PatchRight * ((column - 2) * depth);
            }
            // Warp a fronto-parallel reference patch into the neighbour at this depth.
            // This accounts for camera rotation and perspective within the patch.
            for (var dy = -2; dy <= 2 && valid; dy++)
            {
                var down = view.PatchDown * (dy * depth);
                for (var dx = -2; dx <= 2; dx++)
                {
                    var q = columns[dx + 2] + down;
                    var u = q.X / q.Z * focal + halfWidth;
                    var v = q.Y / q.Z * focal + halfHeight;
                    var sample = q.Z > 0 ? sampler.Sample(u, v) : float.NaN;
                    if (!float.IsFinite(sample))
                    {
                        valid = false;
                        break;
                    }

                    sum += sample;
                    squared += sample * sample;
                    dot += patch[n++] * sample;
                }
            }

            var variance = squared - sum * sum / 25;
            if (!valid || variance < .0002)
            {
                continue;
            }

            var cost = 1 - Math.Clamp(dot / Math.Sqrt(norm * variance), -1, 1);
            count++;
            if (cost < firstView)
            {
                secondView = firstView;
                firstView = cost;
            }
            else if (cost < secondView)
            {
                secondView = cost;
            }
        }

        // At least two supporting views where available; tolerate one occluded neighbour.
        return count < Math.Min(2, views.Length) ? double.PositiveInfinity : count == 1 ? firstView : (firstView + secondView) * .5;
    }

    internal static double InterpolateDepth(ReadOnlySpan<double> hypotheses, DepthCostValues costs, int bestPlane, double best)
    {
        if (bestPlane == 0 || bestPlane + 1 >= costs.Length)
        {
            return hypotheses[bestPlane];
        }

        return InterpolateNeighbours(hypotheses, bestPlane, best, costs[bestPlane - 1], costs[bestPlane + 1]);
    }

    private static double InterpolateNeighbours(ReadOnlySpan<double> hypotheses, int bestPlane, double best, double left, double right)
    {
        var selectedDepth = hypotheses[bestPlane];
        if (double.IsFinite(left) && double.IsFinite(right))
        {
            var curve = left - 2 * best + right;
            if (curve > 1e-8)
            {
                var offset = Math.Clamp(.5 * (left - right) / curve, -.5, .5);
                var inverseStep = 1 / hypotheses[1] - 1 / hypotheses[0];
                selectedDepth = 1 / (1 / selectedDepth + offset * inverseStep);
            }
        }

        return selectedDepth;
    }
}
