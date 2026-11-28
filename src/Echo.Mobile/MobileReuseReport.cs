namespace Echo.Mobile;

public sealed class MobileReuseReport
{
    public int FeaturePhotos
    {
        get; set;
    }
    public int MatchedPairs
    {
        get; set;
    }
    public int DepthMaps
    {
        get; set;
    }
    public string Alignment { get; set; } = "rebuilt";
}
