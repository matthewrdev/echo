using Echo.Geometry;
using Echo.Models;

namespace Echo.Matching;

public static class PairSearchDistanceEstimator
{
    public static double Resolve(double configuredDistance, IReadOnlyList<Photo> images, IReadOnlyList<CapturePrior> priors)
    {
        if (configuredDistance > 0)
        {
            return configuredDistance;
        }

        var minimum = new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
        var maximum = new V3(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
        var halfViewRatio = double.PositiveInfinity;
        var locatedCount = 0;
        // A capture can include multiple height references. Measure vertical
        // extent within each datum so the first photo cannot determine the range.
        var heightRange = priors.Select(prior => prior.Position)
            .Where(position => position?.Altitude != null)
            .GroupBy(position => position!.AltitudeDatum)
            .Select(group => group.Max(position => position!.Altitude!.Value) - group.Min(position => position!.Altitude!.Value))
            .DefaultIfEmpty(0).Max();
        var uncertainty = 0.0;
        for (var index = 0; index < priors.Count; index++)
        {
            var prior = priors[index];
            if (prior.Position == null)
            {
                continue;
            }

            var centre = prior.Centre;
            minimum = new V3(Math.Min(minimum.X, centre.X), 0, Math.Min(minimum.Z, centre.Z));
            maximum = new V3(Math.Max(maximum.X, centre.X), heightRange, Math.Max(maximum.Z, centre.Z));
            uncertainty = Math.Max(uncertainty, prior.Position.UncertaintyMetres);
            locatedCount++;

            var photo = images[index];
            var validIntrinsics = photo.Width > 0 && photo.Height > 0 && photo.FocalPixels > 0;
            if (validIntrinsics)
            {
                halfViewRatio = Math.Min(halfViewRatio, Math.Min(photo.Width, photo.Height) / (2 * photo.FocalPixels));
            }
        }

        var spread = (maximum - minimum).Length;
        var insufficientMetadata = locatedCount < 2 || !double.IsFinite(halfViewRatio) || spread < 1;
        if (insufficientMetadata)
        {
            return 500;
        }

        // Extend the narrowest viewing cone across the capture footprint, with margin
        // for GPS uncertainty. This is a shortlist heuristic, not a measured subject range.
        return Math.Clamp(2 * (spread + uncertainty) / Math.Max(.01, halfViewRatio), 1, 5000);
    }
}
