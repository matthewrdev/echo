namespace Echo.Models;

public sealed record PerformancePrioritySample(double ElapsedMilliseconds, string Stage, int HighestThreadPriority);
