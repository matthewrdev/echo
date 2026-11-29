using Echo.Geometry;
using Echo.Models;

namespace Echo.Texturing.Rasterization;

internal static class TextureRestorationBrush
{
    public static double Influence(TextureRestorationStroke stroke, V3 point)
    {
        var influence = 0d;
        foreach (var sample in stroke.Samples)
        {
            var delta = point - new V3(sample.Centre);
            var normal = new V3(sample.Normal);
            var depth = delta.Dot(normal);
            var radial = delta - normal * depth;
            var distance = Math.Sqrt(radial.Dot(radial) / (sample.Radius * sample.Radius) + depth * depth / (sample.Depth * sample.Depth));
            var feather = Math.Clamp((1 - distance) * 2, 0, 1);
            influence = Math.Max(influence, feather * feather * (3 - 2 * feather));
        }

        return influence * stroke.Strength;
    }

}
