namespace Echo.Texturing.Charts;

public sealed record TextureChartAttempt(string Phase, string Method, TextureChartFailure Failure, int Attempts, long TriangleVisits);
