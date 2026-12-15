using Echo.Models;

namespace Echo.Compute;

public interface IComputeService
{
    Echo.Resources.ResourceSession? Resources => null;
    long MaximumBufferBytes => Resources?.Hardware.MaximumBufferBytes ?? int.MaxValue;
    int MatchingConcurrency => 1;
    string GetImplementation(ComputeOperation operation);
    long MemoryBudgetBytes
    {
        get;
    }
    bool CanAllocate(long byteCount, ComputeBackend backend);
    void RecordExecution(ComputeExecution execution);
    ComputeScope BeginScope(long memoryBudgetBytes);
    IComputeSession? Open(ComputeBackend backend, CancellationToken cancellation);
    IComputeSession? OpenForMatching(ComputeBackend backend, long requiredBytes, CancellationToken cancellation) => Open(backend, cancellation);
}
