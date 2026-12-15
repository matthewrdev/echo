using Echo.Resources;

namespace Echo.Compute.Metal;

public sealed class MetalHardwareProbe : IHardwareProbe
{
    public ResourceHardware? Read()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            return null;
        }

        try
        {
            if (MetalComputeNative.Limits(out var budget, out var maximum, out var unified, out var performance, out var efficiency) == 0)
            {
                return null;
            }

            return ResourceSizing.Host() with
            {
                AcceleratorBytes = budget,
                MaximumBufferBytes = Math.Min(int.MaxValue, maximum),
                UnifiedMemory = unified != 0,
                PerformanceCores = performance,
                EfficiencyCores = efficiency
            };
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }
}
