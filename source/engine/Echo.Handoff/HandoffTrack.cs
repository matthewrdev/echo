using Echo.Models;

namespace Echo.Handoff;

public sealed record HandoffTrack(string Name, HandoffTrackPoint[][] Segments)
{
    public void Validate()
    {
        var invalidName = string.IsNullOrWhiteSpace(Name) || Name.Any(char.IsControl);
        var invalidSegments = Segments is not { Length: > 0 and <= 5000 };
        if (invalidName || invalidSegments)
        {
            throw new EchoException("A planned track needs a name and coordinates.", 2);
        }

        var count = 0;
        var hasLength = false;
        foreach (var segment in Segments!)
        {
            var invalid = segment == null || segment.Length < 2;
            if (invalid || segment!.Any(point => point == null || !point.IsValid()))
            {
                throw new EchoException("Invalid planned track coordinates.", 2);
            }

            count += segment!.Length;
            var first = segment[0];
            hasLength |= segment.Any(point => point.Latitude != first.Latitude || Math.Abs(point.Longitude - first.Longitude) % 360 != 0);
        }

        if (count > 10000 || !hasLength)
        {
            throw new EchoException("A planned track needs 2–10,000 points and positive length.", 2);
        }
    }
}
