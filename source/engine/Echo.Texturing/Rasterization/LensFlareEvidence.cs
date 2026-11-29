using Echo.Geometry;

namespace Echo.Texturing.Rasterization;

internal static class LensFlareEvidence
{
    public static V3 Measure(V3 source, V3 reference, double sourceContrast, double referenceContrast)
    {
        var delta = source - reference;
        var minimum = Math.Min(delta.X, Math.Min(delta.Y, delta.Z));
        var maximum = Math.Max(delta.X, Math.Max(delta.Y, delta.Z));
        var neutralWash = minimum >= 12 && maximum <= 85 && maximum - minimum <= 24;
        var lostContrast = referenceContrast >= 8 && sourceContrast < referenceContrast * .8;
        var clipped = Math.Max(source.X, Math.Max(source.Y, source.Z)) >= 248;
        return neutralWash && lostContrast && !clipped ? delta : default;
    }

}
