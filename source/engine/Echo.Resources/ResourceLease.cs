namespace Echo.Resources;

public sealed class ResourceLease : IDisposable
{
    private ResourceSession? owner;

    internal ResourceLease(ResourceSession owner, ResourceAllocation allocation)
    {
        this.owner = owner;
        Allocation = allocation;
    }

    public ResourceAllocation Allocation
    {
        get;
    }
    public void Dispose() => Interlocked.Exchange(ref owner, null)?.Release(Allocation);
}
