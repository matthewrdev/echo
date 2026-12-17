using System.Numerics;

namespace Echo.Depth;

internal static class DepthCostValidation
{
    internal static void ValidateCosts(ReadOnlySpan<float> costs)
    {
        // Positive infinity denotes insufficient support. All other costs must be in [0, 2].
        var maximum = new Vector<float>(2);
        var unsupported = new Vector<float>(float.PositiveInfinity);
        var index = 0;
        for (; index <= costs.Length - Vector<float>.Count; index += Vector<float>.Count)
        {
            var values = new Vector<float>(costs[index..]);
            var valid = Vector.GreaterThanOrEqual(values, Vector<float>.Zero) & Vector.LessThanOrEqual(values, maximum);
            if ((valid | Vector.Equals(values, unsupported)) != Vector<int>.AllBitsSet)
            {
                throw new DepthAccelerationException("Metal returned an invalid stereo cost.");
            }
        }

        foreach (var cost in costs[index..])
        {
            if (!(cost >= 0 && cost <= 2) && !float.IsPositiveInfinity(cost))
            {
                throw new DepthAccelerationException("Metal returned an invalid stereo cost.");
            }
        }
    }
}
