using Echo.Texturing.Layout;

namespace Echo.Texturing.Charts;

// Patches are immutable throughout a merge pass. Keep their local key and
// boundary lookups until they are replaced by an accepted union.
internal sealed class TextureChartPatchIndex
{
    public TextureChartPatchIndex(TextureChartGeometry geometry, TexturePatch patch)
    {
        foreach (var key in patch.Coordinates.Keys)
        {
            Keys.Add(key, Keys.Count);
        }

        for (var face = 0; face < patch.Faces.Count; face++)
        {
            Faces.Add(patch.Faces[face], face);
        }

        for (var face = 0; face < patch.Faces.Count; face++)
        {
            for (var edge = 0; edge < 3; edge++)
            {
                var neighbour = geometry.Neighbours[patch.Faces[face] * 3 + edge];
                if (neighbour >= 0 && !Faces.ContainsKey(neighbour))
                {
                    BoundaryCorners.Add(face * 3 + edge);
                }
            }
        }
    }

    public Dictionary<int, int> Keys { get; } = [];
    public Dictionary<int, int> Faces { get; } = [];
    public List<int> BoundaryCorners { get; } = [];
}
