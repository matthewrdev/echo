using Echo.Geometry;
using Echo.Models;

namespace Echo.Pipeline.Tiles;

internal static class TileColourCorrections
{
    public static IReadOnlyDictionary<string, V3> Average(Surface surface, IReadOnlyList<V3> offsets,
        CancellationToken cancellation)
    {
        var sums = new Dictionary<string, V3>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var corner = 0; corner < offsets.Count; corner++)
        {
            cancellation.ThrowIfCancellationRequested();
            var image = surface.SourceImages[corner / 3];
            if (!string.IsNullOrEmpty(image))
            {
                sums[image] = sums.GetValueOrDefault(image) + offsets[corner];
                counts[image] = counts.GetValueOrDefault(image) + 1;
            }
        }

        return sums.ToDictionary(pair => pair.Key, pair => pair.Value / counts[pair.Key], StringComparer.Ordinal);
    }
}
