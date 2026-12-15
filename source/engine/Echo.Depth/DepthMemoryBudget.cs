using Echo.Models;

namespace Echo.Depth;

internal static class DepthMemoryBudget
{
    public static int ResolveMegabytes(int configuredMegabytes, long availableBytes)
    {
        if (configuredMegabytes != 0)
        {
            return configuredMegabytes;
        }

        return (int)Math.Min(int.MaxValue, Echo.Resources.ResourceSizing.AutomaticBytes(availableBytes, 0, 0) / (1024 * 1024));
    }
}
