using System.Runtime.InteropServices;
using Echo.Compute;

namespace Echo.Tests;

internal sealed class RecordingCloudComputeSession : IComputeStreamingSession
{
    private readonly IComputeSession inner;
    private readonly RecordingCloudComputeService owner;

    public RecordingCloudComputeSession(IComputeSession inner, RecordingCloudComputeService owner)
    {
        this.inner = inner;
        this.owner = owner;
    }

    public string Device => inner.Device;
    public void Allocate(int slot, int bytes) => inner.Allocate(slot, bytes);
    public void Upload<T>(int slot, ReadOnlySpan<T> values) where T : unmanaged => inner.Upload(slot, values);
    public void UploadRange<T>(int slot, int offset, ReadOnlySpan<T> values) where T : unmanaged
    {
        if (slot == 1)
        {
            owner.UploadedDepthBytes += MemoryMarshal.AsBytes(values).Length;
        }

        inner.UploadRange(slot, offset, values);
    }

    public void Dispatch(ComputeKernel kernel, int count, ReadOnlySpan<int> parameters)
    {
        if (owner.FailNextDispatch)
        {
            owner.FailNextDispatch = false;
            throw new ComputeException("Injected cloud dispatch failure");
        }

        inner.Dispatch(kernel, count, parameters);
    }

    public bool SupportsStreaming => !owner.DisableStreaming && inner is IComputeStreamingSession { SupportsStreaming: true };

    public void DispatchBound(ComputeKernel kernel, int count, ReadOnlySpan<int> parameters, ReadOnlySpan<int> slots)
    {
        ((IComputeStreamingSession)inner).DispatchBound(kernel, count, parameters, slots);
    }

    public void Submit()
    {
        owner.Submissions++;
        if (owner.FailOnSubmission == owner.Submissions)
        {
            throw new ComputeException("Injected cloud submission failure");
        }

        ((IComputeStreamingSession)inner).Submit();
        owner.InFlight++;
        owner.MaximumInFlight = Math.Max(owner.MaximumInFlight, owner.InFlight);
    }

    public void Read<T>(int slot, Span<T> destination) where T : unmanaged
    {
        if (owner.FailNextRead)
        {
            owner.FailNextRead = false;
            throw new ComputeException("Injected cloud read failure");
        }

        inner.Read(slot, destination);
        owner.Reads++;
        owner.InFlight = 0;
    }
    public void Dispose()
    {
        owner.Disposals++;
        owner.InFlight = 0;
        inner.Dispose();
    }
}
