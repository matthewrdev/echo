using System.Text;
using Echo.Telemetry;
using Echo.Models;
using System.Buffers;
using Echo.Geometry;
using System.Diagnostics;

namespace Echo.Depth.Metal;

internal sealed class MetalDepthCostSession : IDepthCostSession
{
    private readonly MetalDepthHandle handle;
    private readonly V3 origin;
    private readonly IPerformanceTrace trace;
    private readonly PerformanceBatchRecorder? batchTrace;
    private readonly SemaphoreSlim buffers = new(2, 2);
    private readonly object bufferGate = new();
    private readonly Stack<int> available = new([1, 0]);
    private readonly StringBuilder[] errors = [new(2048), new(2048)];

    public MetalDepthCostSession(MetalDepthHandle handle, string device, string shaderHash, V3 origin, IPerformanceTrace trace)
    {
        this.handle = handle;
        this.origin = origin;
        this.trace = trace;
        batchTrace = trace.CreateBatchRecorder("Stereo depth cost batch", PerformanceBackend.Metal);
        Device = device;
        Implementation = "echo-metal-stereo-cost-2; relative origin; safe math; precise functions; fp-contract=off; shader-sha256=" + shaderHash;
    }

    public string Device
    {
        get;
    }
    public string Implementation
    {
        get;
    }

    public int Calculate(V3 centre, IReadOnlyList<DepthSearchSample> samples, float[] costs, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (samples.Count == 0)
        {
            return 0;
        }

        using var span = batchTrace == null ? trace.Begin("Stereo depth cost batch", PerformanceSpanKind.Compute, PerformanceBackend.Metal) : null;
        var recording = span != null || batchTrace != null;
        var status = PerformanceStatus.Completed;
        var packingStarted = recording ? Stopwatch.GetTimestamp() : 0;
        var packedAt = 0L;
        var acquiredAt = 0L;
        var finishedAt = 0L;
        var gpu = 0.0;
        var planeCount = samples[0].Hypotheses.Length;
        var costCount = checked(samples.Count * planeCount);
        if (costs.Length < costCount)
        {
            throw new ArgumentException("The result buffer is too small for the depth batch.", nameof(costs));
        }

        var sharedPlanes = samples.Count > 1;
        for (var index = 1; index < samples.Count && sharedPlanes; index++)
        {
            sharedPlanes = samples[index].Hypotheses.Equals(samples[0].Hypotheses);
        }

        var jobs = ArrayPool<float>.Shared.Rent(checked(samples.Count * 32));
        var depths = ArrayPool<float>.Shared.Rent(sharedPlanes ? planeCount : costCount);
        try
        {
            for (var index = 0; index < samples.Count; index++)
            {
                var sample = samples[index];
                if (sample.Hypotheses.Length != planeCount || sample.Patch.Length != 25)
                {
                    throw new ArgumentException("All samples in a depth batch must have the same hypothesis count and 25 patch values.", nameof(samples));
                }

                var job = jobs.AsSpan(index * 32, 32);
                var patch = sample.Patch.Span;
                var hypotheses = sample.Hypotheses.Span;
                job[0] = (float)(centre.X - origin.X);
                job[1] = (float)(centre.Y - origin.Y);
                job[2] = (float)(centre.Z - origin.Z);
                job[3] = (float)sample.Ray.X;
                job[4] = (float)sample.Ray.Y;
                job[5] = (float)sample.Ray.Z;
                job[6] = (float)sample.Norm;
                for (var element = 0; element < 25; element++)
                {
                    job[7 + element] = (float)patch[element];
                }

                if (!sharedPlanes || index == 0)
                {
                    for (var plane = 0; plane < planeCount; plane++)
                    {
                        depths[(sharedPlanes ? 0 : index * planeCount) + plane] = (float)hypotheses[plane];
                    }
                }
            }

            packedAt = recording ? Stopwatch.GetTimestamp() : 0;
            buffers.Wait(cancellation);
            int slot;
            lock (bufferGate)
            {
                slot = available.Pop();
            }

            try
            {
                acquiredAt = recording ? Stopwatch.GetTimestamp() : 0;
                cancellation.ThrowIfCancellationRequested();
                var error = errors[slot];
                error.Clear();
                if (MetalDepthNative.Calculate(handle, jobs, samples.Count, depths, planeCount, sharedPlanes ? 0 : 1, costs, slot, out gpu, error, error.Capacity) != 0)
                {
                    throw new DepthAccelerationException(error.ToString());
                }

                finishedAt = recording ? Stopwatch.GetTimestamp() : 0;
            }
            finally
            {
                lock (bufferGate)
                {
                    available.Push(slot);
                }

                buffers.Release();
            }

            cancellation.ThrowIfCancellationRequested();
            return costCount;
        }
        catch (OperationCanceledException)
        {
            status = PerformanceStatus.Cancelled;
            span?.Complete(status);
            throw;
        }
        catch
        {
            status = PerformanceStatus.Failed;
            span?.Complete(status);
            throw;
        }
        finally
        {
            span?.Measure(costCount, gpuMilliseconds: gpu);
            if (recording && finishedAt > 0)
            {
                // Aggregate only: retaining three extra spans for every batch would
                // add substantial allocation and journal overhead to the depth loop.
                Measurement("Depth batch input packing", Stopwatch.GetElapsedTime(packingStarted, packedAt).TotalMilliseconds, "ms");
                Measurement("Depth buffer queue wait", Stopwatch.GetElapsedTime(packedAt, acquiredAt).TotalMilliseconds, "ms");
                Measurement("Depth native execution and readback", Stopwatch.GetElapsedTime(acquiredAt, finishedAt).TotalMilliseconds, "ms");
                Measurement("Depth samples per batch", samples.Count, "samples");
            }

            batchTrace?.Record(Stopwatch.GetElapsedTime(packingStarted).TotalMilliseconds, costCount, gpu, status);
            ArrayPool<float>.Shared.Return(jobs);
            ArrayPool<float>.Shared.Return(depths);
        }
    }

    private void Measurement(string name, double value, string unit)
    {
        if (batchTrace != null)
        {
            batchTrace.Measurement(name, value, unit);
        }
        else
        {
            trace.Measurement(name, value, unit);
        }
    }

    public void Dispose()
    {
        batchTrace?.Dispose();
        handle.Dispose();
        buffers.Dispose();
    }
}
