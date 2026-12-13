using Echo.Models;

namespace Echo.Mobile;

public sealed class MobilePhotoInput
{
    public Attitude? Attitude
    {
        get; set;
    }
    public GeoPosition? Gps
    {
        get; set;
    }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Width
    {
        get; set;
    }
    public int Height
    {
        get; set;
    }
    public double FocalPixels
    {
        get; set;
    }
}
