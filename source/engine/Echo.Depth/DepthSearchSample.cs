using Echo.Geometry;

namespace Echo.Depth;

public readonly record struct DepthSearchSample
{
    public const int SupportWindowSize = 32;
    public const double AcceptanceThreshold = .18;

    public int PixelIndex
    {
        get; init;
    }

    // Optional first plane of a conservative support interval on the
    // shared inverse-depth grid. A match inside still needs the full search.
    public int? SupportWindowStart
    {
        get; init;
    }
    public V3 Ray
    {
        get; init;
    }
    public ReadOnlyMemory<double> Patch
    {
        get; init;
    }
    public double Norm
    {
        get; init;
    }
    public ReadOnlyMemory<double> Hypotheses
    {
        get; init;
    }
}
