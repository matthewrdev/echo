namespace Echo.Depth;

// Stereo is the existing per-image checkpoint contract. Only fusion
// and subsequent stages prefer local observations on long camera tracks.
public sealed record SubjectDistanceLimits(SubjectDistancePlan Stereo, SubjectCoverage? Geometry = null)
{
    public double? GeometryLimit => Geometry?.Limit;
}
