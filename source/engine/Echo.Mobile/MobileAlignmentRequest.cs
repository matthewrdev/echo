using Echo.Models;

namespace Echo.Mobile;

public sealed class MobileAlignmentRequest
{
    public GpsPolygon? Polygon
    {
        get; set;
    }
    public MobileProcessingSettings Settings { get; set; } = new();
    public string? CacheDirectory
    {
        get; set;
    }
    public bool FinalRefinement
    {
        get; set;
    }
    public int Version { get; set; } = 1;
    public string Target { get; set; } = "alignment";
    public string CaptureId { get; set; } = "";
    public string Name { get; set; } = "";
    public string InputDirectory { get; set; } = "";
    public string OutputPath { get; set; } = "";
    public List<MobilePhotoInput> Photos { get; set; } = [];
}
