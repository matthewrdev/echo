namespace Echo.Benchmarks;

public sealed record TextureChartAuditResult
{
    public double Coverage
    {
        get; init;
    }
    public double PhotographicTexelsPerWorldUnit
    {
        get; init;
    }
    public double PhotographicAreaAboveThreeToOneStretch
    {
        get; init;
    }
    public double PhotographicAreaBelowHalfDensity
    {
        get; init;
    }
    public int FoldedTriangles
    {
        get; init;
    }
    public long OverlappingPixelSamples
    {
        get; init;
    }
    public int MissingFaces
    {
        get; init;
    }
    public int RepeatedFaces
    {
        get; init;
    }
}
