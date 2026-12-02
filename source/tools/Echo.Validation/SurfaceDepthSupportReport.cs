namespace Echo.Validation;

public readonly record struct SurfaceDepthSupportReport(
    int SampleCount,
    int PhotographedSamples,
    int SupportedSamples,
    int SupportedPhotographedSamples,
    double SurfaceArea)
{
    public double SupportedSurfaceFraction => (double)SupportedSamples / SampleCount;
    public double SupportedPhotographedFraction => PhotographedSamples > 0 ? (double)SupportedPhotographedSamples / PhotographedSamples : 0;
    public double SupportedPhotographedArea => SurfaceArea * SupportedPhotographedSamples / SampleCount;
}
