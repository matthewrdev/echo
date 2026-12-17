namespace Echo.Depth;

// Each row holds the first winning index, its left, centre and right costs,
// then one bit per competing plane in ascending hypothesis order.
public static class DepthCostSummary
{
    public static int Stride(int planes) => 4 + (planes + 31) / 32;

    internal static void Validate(ReadOnlySpan<float> values, int planes)
    {
        var stride = Stride(planes);
        for (var offset = 0; offset < values.Length; offset += stride)
        {
            var winner = BitConverter.SingleToInt32Bits(values[offset]);
            if ((uint)winner >= planes)
            {
                throw new DepthAccelerationException("Metal returned an invalid winning plane.");
            }

            DepthCostValidation.ValidateCosts(values.Slice(offset + 1, 3));
            var last = BitConverter.SingleToUInt32Bits(values[offset + stride - 1]);
            if (planes % 32 != 0 && (last >> (planes % 32)) != 0)
            {
                throw new DepthAccelerationException("Metal returned an invalid competitor mask.");
            }
        }
    }
}
