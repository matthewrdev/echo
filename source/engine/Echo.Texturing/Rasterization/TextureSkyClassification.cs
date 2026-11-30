using Echo.Models;

namespace Echo.Texturing.Rasterization;

internal static class TextureSkyClassification
{
    public static bool IsSky(SemanticMap map, double u, double v)
    {
        var valid = map.Width > 0 && map.Height > 0
            && (long)map.Width * map.Height == map.SkySamples.Count;
        if (!valid)
        {
            return false;
        }

        // A smooth grey rock face can look like sky to a colour heuristic.
        // Require agreement from all four surrounding semantic cells before
        // allowing the guard to relocate any source samples in this region.
        var x = Math.Clamp((int)Math.Floor(u * map.Width - .5), 0, map.Width - 1);
        var y = Math.Clamp((int)Math.Floor(v * map.Height - .5), 0, map.Height - 1);
        var nextX = Math.Min(x + 1, map.Width - 1);
        var nextY = Math.Min(y + 1, map.Height - 1);
        var minimum = Math.Min(Math.Min(map.SkySamples[y * map.Width + x], map.SkySamples[y * map.Width + nextX]),
            Math.Min(map.SkySamples[nextY * map.Width + x], map.SkySamples[nextY * map.Width + nextX]));
        return minimum >= 204;
    }
}
