namespace Echo.Rendering;

public sealed record ModelDensityStatistics(string Scope, string Scale, string Unit, double Minimum,
    double Average, double Maximum, double[] Ticks, int ValidTriangles);
