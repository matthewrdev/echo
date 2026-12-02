namespace Echo.Validation;

public static class QualityGate
{
    public static void Validate(IReadOnlyDictionary<QualityMetric, MetricBounds> limits)
    {
        // Keep the original reconstruction gates mandatory. New surface and
        // texture gates are opt-in, so historic cases retain their contract.
        foreach (var metric in Enum.GetValues<QualityMetric>().Where(metric => metric <= QualityMetric.MainHullDegenerateFaces))
        {
            if (!limits.TryGetValue(metric, out var bounds) || bounds == null)
            {
                throw new InvalidDataException($"Missing acceptance interval: {metric}.");
            }
        }

        foreach (var entry in limits)
        {
            var bounds = entry.Value;
            if (!Enum.IsDefined(entry.Key) || bounds == null)
            {
                throw new InvalidDataException($"Unknown or missing acceptance interval: {entry.Key}.");
            }

            var finite = double.IsFinite(bounds.Minimum) && double.IsFinite(bounds.Maximum);
            if (!finite || bounds.Minimum < 0 || bounds.Maximum < bounds.Minimum)
            {
                throw new InvalidDataException($"Invalid acceptance interval: {entry.Key}.");
            }
        }
    }

    public static List<QualityCheck> Evaluate(IReadOnlyDictionary<QualityMetric, double> measurements,
        IReadOnlyDictionary<QualityMetric, MetricBounds> limits)
    {
        Validate(limits);
        var checks = new List<QualityCheck>();
        foreach (var metric in limits.Keys.Order())
        {
            var bounds = limits[metric];
            var measured = measurements.TryGetValue(metric, out var value) && double.IsFinite(value);
            var passed = measured && value >= bounds.Minimum && value <= bounds.Maximum;
            checks.Add(new QualityCheck(metric, measured ? value : null, bounds.Minimum, bounds.Maximum, passed));
        }

        return checks;
    }
}
