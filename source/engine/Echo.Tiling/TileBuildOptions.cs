using Echo.Models;

namespace Echo.Tiling;

public sealed record TileBuildOptions
{
    public int MaximumWorkers { get; init; } = 1;
    public long MemoryBudgetBytes { get; init; } = long.MaxValue;
    public ComputeBackend Backend { get; init; } = ComputeBackend.Cpu;
    // Enable only when save callbacks and checkpoint writers own independent state.
    public bool ConcurrentPersistence
    {
        get; init;
    }
}
