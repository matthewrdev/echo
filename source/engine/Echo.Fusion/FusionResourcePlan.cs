namespace Echo.Fusion;

public readonly record struct FusionResourcePlan(
    long MemoryBudgetBytes,
    int MaximumGridSamples)
{
    public bool WorkloadLimited
    {
        get; init;
    }
}
