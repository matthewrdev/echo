namespace Echo.Mobile;

public sealed class MobileGuidanceResult
{
    public int CandidateCount
    {
        get; set;
    }
    public int VerifiedCount
    {
        get; set;
    }
    public int CoveredCells
    {
        get; set;
    }
    public string State { get; set; } = "first";
    public string Prompt { get; set; } = "Take a photo to start overlap guidance.";
    public int FeatureCount
    {
        get; set;
    }
    public int MatchCount
    {
        get; set;
    }
    public MobileGuidanceWarp? Warp
    {
        get; set;
    }
    public double MatchQuality
    {
        get; set;
    }
    public List<MobileGuidanceCorrespondence> Correspondences { get; set; } = [];
    public List<MobileGuidanceLine> Lines { get; set; } = [];
    public List<MobileGuidancePoint> Points { get; set; } = [];
}
