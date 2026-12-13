namespace Echo.Models;

public sealed class PhotoLinkingTrace
{
    public string Mode { get; set; } = "";
    public int SequenceWindow
    {
        get; set;
    }
    public int GpsNeighbours
    {
        get; set;
    }
    public int OverlappingViews
    {
        get; set;
    }
    public Dictionary<string, string> Photos { get; set; } = [];
    public IReadOnlyList<PhotoLink> Pairs { get; set; } = [];

    public PhotoLinkingTrace()
    {
    }

    public PhotoLinkingTrace(Settings settings, IReadOnlyList<Photo> photos, IReadOnlyList<PhotoLink> pairs)
    {
        var spatial = settings.GpsPairNeighbours > 0 || settings.FrustumPairNeighbours > 0;
        Mode = settings.MatchAllPairs ? "exhaustive" : spatial ? "smart" : "sequential";
        SequenceWindow = settings.MatchAllPairs ? 0 : settings.PairWindow;
        GpsNeighbours = settings.MatchAllPairs ? 0 : settings.GpsPairNeighbours;
        OverlappingViews = settings.MatchAllPairs ? 0 : settings.FrustumPairNeighbours;
        Photos = photos.ToDictionary(photo => photo.Id, photo => photo.Name);
        Pairs = pairs;
    }
}
