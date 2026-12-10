namespace Echo.Texturing.Charts;

public sealed record TextureChartReport
{
    public int Faces
    {
        get; init;
    }
    public int PromotedInferredFaces
    {
        get; init;
    }
    public double PromotedInferredArea
    {
        get; init;
    }
    public int AbsorbedLabelFaces
    {
        get; init;
    }
    public int SmoothedBoundaryFaces
    {
        get; init;
    }
    public int ExtentSplitCharts
    {
        get; init;
    }

    public int InitialRegions
    {
        get; init;
    }
    public int FinalCharts
    {
        get; init;
    }
    public int TinyCharts
    {
        get; init;
    }
    public int LargestChart
    {
        get; init;
    }
    public long SourceBoundaryEdges
    {
        get; init;
    }
    public long HardBoundaryEdges
    {
        get; init;
    }
    public long TopologyRejectedCandidates
    {
        get; init;
    }
    public int FaceLimitedRegions
    {
        get; init;
    }
    public int RecursiveSplits
    {
        get; init;
    }
    public IReadOnlyList<TextureChartAttempt> Attempts { get; init; } = [];
}
