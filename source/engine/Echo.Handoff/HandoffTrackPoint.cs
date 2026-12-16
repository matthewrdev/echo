using System.Text.Json.Serialization;

namespace Echo.Handoff;

public sealed record HandoffTrackPoint([property: JsonRequired] double Latitude,
    [property: JsonRequired] double Longitude, double? Altitude)
{
    public bool IsValid()
    {
        return Math.Abs(Latitude) <= 85 && Math.Abs(Longitude) <= 180;
    }
}
