using Echo.Models;
using SkiaSharp;

namespace Echo.Texturing.Layout;

internal static class TextureCompletionBudget
{
    public static bool[]? Classify(Surface mesh)
    {
        if (mesh.SourceImages.Count != mesh.Faces.Count)
        {
            return null;
        }

        var inferred = mesh.SourceImages.Select(string.IsNullOrEmpty).ToArray();
        return inferred.Any(value => value) && inferred.Any(value => !value) ? inferred : null;
    }

    public static int Apply(IReadOnlyList<TexturePatch> patches, IReadOnlyList<bool>? inferredFaces,
        CancellationToken cancellation)
    {
        if (inferredFaces == null)
        {
            return 0;
        }

        var inferred = new List<TexturePatch>();
        var inferredArea = 0d;
        var photographedArea = 0d;
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            var area = Area(patch);
            var inferredChart = patch.Faces.Count > 0 && (patch.Inferred ?? patch.Faces.All(face => inferredFaces[face]));
            if (inferredChart)
            {
                inferred.Add(patch);
                inferredArea += area;
            }
            else
            {
                photographedArea += patch.Inferred.HasValue ? area : Area(patch, inferredFaces);
            }
        }

        if (inferredArea <= 0 || photographedArea <= 0)
        {
            return 0;
        }

        // Completed surfaces contain smooth interpolated colour, not photographic
        // detail. Use at most 1/8 of the linear density and cap their combined UV
        // area at 5% of the photographed area, before gutters and vegetation tuning.
        var scale = Math.Min(.125, Math.Sqrt(.05 * photographedArea / inferredArea));
        foreach (var patch in inferred)
        {
            cancellation.ThrowIfCancellationRequested();
            Scale(patch, scale);
        }

        return inferred.Count;
    }

    public static void Scale(TexturePatch patch, double scale)
    {
        foreach (var coordinate in patch.Coordinates.Values)
        {
            coordinate[0] *= scale;
            coordinate[1] *= scale;
        }

        var bounds = patch.Bounds;
        patch.Bounds = new SKRect((float)(bounds.Left * scale), (float)(bounds.Top * scale),
            (float)(bounds.Right * scale), (float)(bounds.Bottom * scale));
    }

    private static double Area(TexturePatch patch, IReadOnlyList<bool>? excludeInferred = null)
    {
        var area = 0d;
        for (var index = 0; index < patch.Triangles.Count; index++)
        {
            if (excludeInferred?[patch.Faces[index]] == true)
            {
                continue;
            }

            var triangle = patch.Triangles[index];
            var a = patch.Coordinates[triangle[0]];
            var b = patch.Coordinates[triangle[1]];
            var c = patch.Coordinates[triangle[2]];
            area += Math.Abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])) / 2;
        }

        return area;
    }
}
