namespace Echo.Models;

public sealed class PhotoLink
{
    public List<string> Reasons { get; set; } = [];
    public int? SequenceGap
    {
        get; set;
    }
    public double? DistanceMetres
    {
        get; set;
    }
    public double? OverlapScore
    {
        get; set;
    }
    public int Matches
    {
        get; set;
    }
    public int? Inliers
    {
        get; set;
    }
    public string A { get; set; } = "";
    public string B { get; set; } = "";
}
