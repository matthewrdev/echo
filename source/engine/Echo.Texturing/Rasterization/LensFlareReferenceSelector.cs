using Echo.Geometry;

namespace Echo.Texturing.Rasterization;

internal static class LensFlareReferenceSelector
{
    public static int Select(IEnumerable<RestorationPhoto> photos, RestorationPhoto source,
        V3 point, V3 normal, double sourceScore, RestorationPhoto[] references, double[] scores)
    {
        var count = 0;
        foreach (var photo in photos)
        {
            if (photo.Photo.Id == source.Photo.Id)
            {
                continue;
            }

            var score = photo.Score(point, normal);
            if (!(score >= sourceScore * .5))
            {
                continue;
            }

            var slot = count;
            while (slot > 0 && score > scores[slot - 1])
            {
                if (slot < references.Length)
                {
                    references[slot] = references[slot - 1];
                    scores[slot] = scores[slot - 1];
                }

                slot--;
            }

            if (slot < references.Length)
            {
                references[slot] = photo;
                scores[slot] = score;
                count = Math.Min(count + 1, references.Length);
            }
        }

        return count;
    }

}
