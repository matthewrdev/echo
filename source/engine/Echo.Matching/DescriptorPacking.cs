using System.Numerics;
using Echo.Models;

namespace Echo.Matching;

internal static class DescriptorPacking
{
    public static DescriptorBlocks? TryPack<T>(ReadOnlySpan<T> right, int leftCount) where T : IFeatureDescriptor
    {
        var lanes = Vector<float>.Count;
        var tooSmall = leftCount < 8 || right.Length < lanes * 2;
        if (tooSmall || !Vector.IsHardwareAccelerated)
        {
            return null;
        }

        var length = right[0].DescriptorData.Length;
        var count = right.Length / lanes * lanes;
        if (length < 8 || (long)count * length > 4 * 1024 * 1024)
        {
            return null;
        }

        var packed = new DescriptorBlocks(count, length);
        for (var i = 0; i < count; i++)
        {
            var descriptor = right[i].DescriptorData.Span;
            if (descriptor.Length != length)
            {
                packed.Dispose();
                return null;
            }

            packed.Set(i, descriptor);
        }

        return packed;
    }
}
