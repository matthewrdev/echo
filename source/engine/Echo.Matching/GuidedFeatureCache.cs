using System.Runtime.CompilerServices;
using Echo.Models;

namespace Echo.Matching;

/// <summary>One recovery pass over immutable feature artifacts. Eviction releases derived data with its source.</summary>
public sealed class GuidedFeatureCache
{
    private readonly ConditionalWeakTable<FeatureSet, Lazy<EpipolarFeatureIndex>> spatial = new();
    private readonly ConditionalWeakTable<FeatureSet, Lazy<float[]>> pixels = new();

    internal EpipolarFeatureIndex Index(FeatureSet image) =>
        spatial.GetValue(image, static source => new Lazy<EpipolarFeatureIndex>(() => new EpipolarFeatureIndex(source.Features))).Value;

    internal float[] Pixels(FeatureSet image) =>
        pixels.GetValue(image, static source => new Lazy<float[]>(() => Pack(source))).Value;

    private static float[] Pack(FeatureSet image)
    {
        var result = new float[checked(image.Features.Count * 2)];
        for (var i = 0; i < image.Features.Count; i++)
        {
            result[i * 2] = (float)image.Features[i].X;
            result[i * 2 + 1] = (float)image.Features[i].Y;
        }

        return result;
    }
}
