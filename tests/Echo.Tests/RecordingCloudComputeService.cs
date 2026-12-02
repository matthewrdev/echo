using Echo.Compute;
using Echo.Models;

namespace Echo.Tests;

internal sealed class RecordingCloudComputeService : IComputeService
{
    private readonly IComputeService inner;

    public RecordingCloudComputeService(IComputeService inner)
    {
        this.inner = inner;
    }

    public long Budget
    {
        get; set;
    }
    public int Opens
    {
        get; set;
    }
    public int Disposals
    {
        get; set;
    }
    public long UploadedDepthBytes
    {
        get; set;
    }
    public bool FailNextDispatch
    {
        get; set;
    }
    public int Submissions
    {
        get; set;
    }
    public int Reads
    {
        get; set;
    }
    public int InFlight
    {
        get; set;
    }
    public int MaximumInFlight
    {
        get; set;
    }
    public int FailOnSubmission
    {
        get; set;
    }
    public bool FailNextRead
    {
        get; set;
    }
    public bool DisableStreaming
    {
        get; set;
    }
    public string GetImplementation(ComputeOperation operation) => inner.GetImplementation(operation);
    public long MemoryBudgetBytes => Budget == 0 ? inner.MemoryBudgetBytes : Budget;
    public bool CanAllocate(long bytes, ComputeBackend backend) => inner.CanAllocate(bytes, backend);
    public void RecordExecution(ComputeExecution execution) => inner.RecordExecution(execution);
    public ComputeScope BeginScope(long bytes) => inner.BeginScope(bytes);
    public IComputeSession? Open(ComputeBackend backend, CancellationToken cancellation)
    {
        var session = inner.Open(backend, cancellation);
        if (session == null)
        {
            return null;
        }

        Opens++;
        return new RecordingCloudComputeSession(session, this);
    }
}
