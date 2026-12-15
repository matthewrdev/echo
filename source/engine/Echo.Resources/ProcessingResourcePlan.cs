using Echo.Models;

namespace Echo.Resources;

public sealed record ProcessingResourcePlan(
    long MemoryBytes,
    long CacheBytes,
    long DiskBytes,
    long HeadroomBytes,
    ProcessingMemoryMode Mode,
    int DepthMemoryBudgetMb)
{
    public long WorkingBytes => MemoryBytes - CacheBytes - HeadroomBytes;
}
