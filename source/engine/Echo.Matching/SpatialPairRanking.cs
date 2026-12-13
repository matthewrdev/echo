using Echo.Geometry;

namespace Echo.Matching;

internal static class SpatialPairRanking
{
    public static CapturePairCandidate Evaluate(CapturePrior source, CapturePrior target, int index, string id, bool useViews)
    {
        var first = source.Position!;
        var second = target.Position!;
        var sameDatum = first.AltitudeDatum == second.AltitudeDatum;
        var comparable = sameDatum && first.Altitude.HasValue && second.Altitude.HasValue;
        var delta = target.Centre - source.Centre;
        var distance = comparable ? delta.Length : Math.Sqrt(delta.X * delta.X + delta.Z * delta.Z);

        // Prefer well located cameras when positions are almost tied. FrustumOverlap
        // separately expands the intersection test by both GPS error estimates.
        var uncertainty = Math.Max(first.UncertaintyMetres, second.UncertaintyMetres);
        var proximity = Math.Sqrt(distance * distance + uncertainty * uncertainty);
        var viewsAvailable = source.Frustum != null && target.Frustum != null;
        var compareViews = useViews && comparable && viewsAvailable;
        if (!compareViews)
        {
            return new CapturePairCandidate(index, id, distance, proximity, null, 0, false);
        }

        var left = source.Frustum!;
        var right = target.Frustum!;
        var overlap = FrustumOverlap.Score(left, right);
        var agreement = Math.Clamp(left.Forward.Dot(right.Forward), -1, 1);
        // A lateral baseline gives parallax. Saturate the bonus once separation
        // clearly exceeds position noise, so distant views cannot win on range alone.
        var lateral = delta.Cross(left.Forward).Length;
        var baseline = lateral / (lateral + Math.Max(1, uncertainty));
        var priority = overlap * (0.75 + 0.25 * agreement) * (1 + 0.35 * baseline);
        var differentElevation = Math.Abs(delta.Y) >= Math.Max(3, uncertainty);
        var differentTilt = Math.Abs(source.Attitude!.Pitch - target.Attitude!.Pitch) >= 8;
        return new CapturePairCandidate(index, id, distance, proximity, overlap, priority, differentElevation || differentTilt);
    }

    public static int CompareDistance(CapturePairCandidate left, CapturePairCandidate right)
    {
        var distance = left.ProximityCost.CompareTo(right.ProximityCost);
        return distance != 0 ? distance : string.CompareOrdinal(left.ImageId, right.ImageId);
    }

    public static int CompareOverlap(CapturePairCandidate left, CapturePairCandidate right)
    {
        var score = right.ViewPriority.CompareTo(left.ViewPriority);
        return score != 0 ? score : CompareDistance(left, right);
    }

    public static bool RepeatsView(CapturePrior candidate, List<CapturePrior> selected)
    {
        var view = candidate.Frustum;
        if (view == null)
        {
            return false;
        }

        foreach (var prior in selected)
        {
            var other = prior.Frustum;
            if (other == null || candidate.Position!.AltitudeDatum != prior.Position!.AltitudeDatum)
            {
                continue;
            }

            // Only defer nearly identical views. Never merge photos based on GPS alone.
            var tolerance = Math.Clamp(Math.Min(view.Uncertainty, other.Uncertainty), 0.5, 2);
            var similarLens = Math.Abs(view.HalfWidthRatio - other.HalfWidthRatio) < 0.05 * view.HalfWidthRatio
                && Math.Abs(view.HalfHeightRatio - other.HalfHeightRatio) < 0.05 * view.HalfHeightRatio;
            var nearby = (view.Centre - other.Centre).Length < tolerance;
            var parallel = view.Forward.Dot(other.Forward) > 0.9986 && view.Right.Dot(other.Right) > 0.9986;
            if (nearby && parallel && similarLens)
            {
                return true;
            }
        }

        return false;
    }
}
