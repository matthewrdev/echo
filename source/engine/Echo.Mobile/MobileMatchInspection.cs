using Echo.Models;

namespace Echo.Mobile;

public sealed class MobileMatchInspection
{
    public string A { get; set; } = "";
    public string B { get; set; } = "";
    public int WidthA
    {
        get; set;
    }
    public int WidthB
    {
        get; set;
    }
    public int Height
    {
        get; set;
    }
    public int Total
    {
        get; set;
    }
    public List<Match> Matches { get; set; } = [];
}
