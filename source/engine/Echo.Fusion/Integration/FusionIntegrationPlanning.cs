using System.Numerics;
using Echo.Resources;

namespace Echo.Fusion;

internal static class FusionIntegrationPlanning
{
    public static FusionIntegrationPlan Resolve(long memoryBytes, long computeBytes, long cells = long.MaxValue, long depths = long.MaxValue, int largestDepthMap = 0, long maximumBufferBytes = int.MaxValue)
    {
        var budget = Math.Max(262144, Math.Min(memoryBytes / 8, computeBytes >= 262144 ? computeBytes : memoryBytes / 8));
        var batch = PowerOfTwo(Math.Max(1024, Echo.Resources.ResourceSizing.Batch(long.MaxValue, budget, 256, 262144)));
        var depthCapacity = PowerOfTwo(Math.Clamp(budget / 16, 4096, 32 * 1024 * 1024));
        // Each job and accumulator is a float4. Tiled depths are individual floats.
        var bufferBytes = Math.Clamp(maximumBufferBytes, 16, int.MaxValue);
        batch = Math.Min(batch, PowerOfTwo(bufferBytes / 16));
        depthCapacity = Math.Min(depthCapacity, PowerOfTwo(bufferBytes / sizeof(float)));
        batch = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(cells, 1, batch));
        depthCapacity = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(depths, 4, depthCapacity));
        // Resident maps are charged to the compute budget, with room for job,
        // accumulation and camera buffers. Host staging stays bounded separately.
        var residentBudget = Math.Min(memoryBytes - memoryBytes / 4, computeBytes) - batch * 48L - 2 * 1024 * 1024;
        // Only bank-local offsets cross the Int32 bridge. The sum can exceed 2^31 samples.
        var bankCapacity = (int)(Math.Min(int.MaxValue, maximumBufferBytes) / sizeof(float));
        // Plan in samples so aggregate counts above the 32-bit bridge and
        // the unknown-size sentinel never overflow a byte conversion.
        var placement = ResourceSizing.Place(depths, largestDepthMap, residentBudget / sizeof(float),
            bankCapacity, banked: true, tiled: true);
        var resident = placement.Mode is AcceleratorMode.Resident or AcceleratorMode.Banked ? depths : 0;
        var checkpoint = PowerOfTwo(Math.Clamp(memoryBytes / 32 / 20, batch, 4 * 1024 * 1024));
        checkpoint = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(cells, 1, checkpoint));
        return new FusionIntegrationPlan(batch, depthCapacity, resident, checkpoint, bankCapacity);
    }

    private static int PowerOfTwo(long count) => 1 << BitOperations.Log2((uint)count);
}
