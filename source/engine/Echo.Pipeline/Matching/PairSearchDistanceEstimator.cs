using Echo.Geometry;
using Echo.Models;

namespace Echo.Pipeline.Matching;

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
        var altitudeOrigin = priors.FirstOrDefault(prior => prior.Position?.Altitude != null)?.Position;
        var uncertainty = 0.0;
        for (var index = 0; index < priors.Count; index++)
        {
            var prior = priors[index];
            if (prior.Position == null)
            {
                continue;
            }

            var comparableAltitude = prior.Position.Altitude.HasValue
                && prior.Position.AltitudeDatum == altitudeOrigin?.AltitudeDatum;
            var height = comparableAltitude ? prior.Position.Altitude!.Value - altitudeOrigin!.Altitude!.Value : 0;
            var centre = new V3(prior.Centre.X, height, prior.Centre.Z);
            minimum = new V3(Math.Min(minimum.X, centre.X), Math.Min(minimum.Y, centre.Y), Math.Min(minimum.Z, centre.Z));
            maximum = new V3(Math.Max(maximum.X, centre.X), Math.Max(maximum.Y, centre.Y), Math.Max(maximum.Z, centre.Z));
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
