namespace Echo.Optimization;

internal readonly record struct Link(Observation A, Observation B, double Score, int Ordinal);
