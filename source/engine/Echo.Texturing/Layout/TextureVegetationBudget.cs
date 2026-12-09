using SkiaSharp;

namespace Echo.Texturing.Layout;

public static class TextureVegetationBudget
{
    public static double ResolveScale(IReadOnlyList<TexturePatch> patches, IReadOnlyList<bool> vegetationFaces,
        double requestedScale)
    {
        double vegetationArea = 0;
        double protectedArea = 0;
        foreach (var patch in patches)
        {
            var area = (double)patch.Bounds.Width * patch.Bounds.Height;
            if (patch.Faces.Count > 0 && patch.Faces.All(face => vegetationFaces[face]))
            {
                vegetationArea += area;
            }
            else
            {
                protectedArea += area;
            }
        }

        // A density ratio alone cannot bound foliage's share when it has much
        // more chart area than rock. Reserve 90% of chart content for protected
        // surfaces. Packing gutters are additional and measured by the planner.
        var keepRequestedScale = requestedScale >= 1 || vegetationArea <= 0 || protectedArea <= 0;
        if (keepRequestedScale)
        {
            return requestedScale;
        }

        return Math.Min(requestedScale, Math.Sqrt(protectedArea / (9 * vegetationArea)));
    }

    public static int Apply(IReadOnlyList<TexturePatch> patches, IReadOnlyList<bool>? vegetationFaces, double linearScale)
    {
        if (vegetationFaces == null)
        {
            return 0;
        }

        if (!double.IsFinite(linearScale) || linearScale is <= 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(linearScale));
        }

        var count = 0;
        foreach (var patch in patches)
        {
            if (patch.Faces.Count == 0 || patch.Faces.Any(face => !vegetationFaces[face]))
            {
                continue;
            }

            foreach (var coordinate in patch.Coordinates.Values)
            {
                coordinate[0] *= linearScale;
                coordinate[1] *= linearScale;
            }

            var bounds = patch.Bounds;
            patch.Bounds = new SKRect((float)(bounds.Left * linearScale), (float)(bounds.Top * linearScale),
                (float)(bounds.Right * linearScale), (float)(bounds.Bottom * linearScale));
            count++;
        }

        return count;
    }
}
