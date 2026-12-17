using System.Numerics;
using Echo.Models;

namespace Echo.Pipeline.Filtering;

/// <summary>Each bit identifies the same focal terrain sample across all photos of one filter.</summary>
public sealed class TerrainFootprint
{
    public Dictionary<string, byte[]> Visible { get; set; } = [];

    public bool Allows(PhotoLink pair)
    {
        if (pair.Reasons.Contains("tie") || pair.Reasons.Contains("overlap"))
        {
            return true;
        }

        if (!Visible.TryGetValue(pair.A, out var left) || !Visible.TryGetValue(pair.B, out var right))
        {
            return true;
        }

        // Compare against the narrower footprint so a wide shot can support a detail shot.
        var shared = 0;
        var first = 0;
        var second = 0;
        for (var index = 0; index < left.Length; index++)
        {
            shared += BitOperations.PopCount((uint)(left[index] & right[index]));
            first += BitOperations.PopCount((uint)left[index]);
            second += BitOperations.PopCount((uint)right[index]);
        }

        return shared > 0 && shared * 10 >= Math.Min(first, second);
    }
}
