namespace Echo.Models;

public sealed record PerformancePowerSample(double ElapsedMilliseconds, string Stage, PowerState Power);
