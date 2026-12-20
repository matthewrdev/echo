using System.Text;
using System.Runtime.Intrinsics;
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

    private void Pack(ReadOnlySpan<double> input, Span<float> output)
    {
        var index = 0;
        for (; index <= input.Length - 4; index += 4)
        {
            var first = Vector128.Create(input[index..]);
            var second = Vector128.Create(input[(index + 2)..]);
            Vector128.Narrow(first, second).CopyTo(output[index..]);
        }

        for (; index < input.Length; index++)
        {
            output[index] = (float)input[index];
        }
    }

    public int Calculate(V3 centre, IReadOnlyList<DepthSearchSample> samples, float[] costs, CancellationToken cancellation)
        => CalculateBatch(centre, samples, costs, cancellation, false, out _);

    public int CalculateGlobal(V3 centre, IReadOnlyList<DepthSearchSample> samples, float[] costs, CancellationToken cancellation, out bool summarized)
        => CalculateBatch(centre, samples, costs, cancellation, true, out summarized);

    private int CalculateBatch(V3 centre, IReadOnlyList<DepthSearchSample> samples, float[] costs,
        CancellationToken cancellation, bool global, out bool summarized)
    {
        summarized = false;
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
        var written = costCount;
        if (costs.Length < costCount)
        {
            throw new ArgumentException("The result buffer is too small for the depth batch.", nameof(costs));
        }

        var sharedPlanes = samples.Count > 1;
        var hasWindow = samples[0].SupportWindowStart.HasValue;
        for (var index = 1; index < samples.Count && sharedPlanes; index++)
        {
            var sample = samples[index];
            sharedPlanes = sample.Hypotheses.Equals(samples[0].Hypotheses);
            hasWindow |= sample.SupportWindowStart.HasValue;
        }

        var largeBatch = planeCount >= 32 && samples.Count >= 128;
        var reduce = global && sharedPlanes && largeBatch;
        var windowAligned = planeCount % DepthSearchSample.SupportWindowSize == 0;
        var screen = reduce && hasWindow && windowAligned;
        var jobLength = checked(samples.Count * 32);
        var jobs = ArrayPool<float>.Shared.Rent(checked(jobLength + (screen ? samples.Count : 0)));
        var depths = ArrayPool<float>.Shared.Rent(sharedPlanes ? planeCount : costCount);
        try
        {
            var relative = centre - origin;
            for (var index = 0; index < samples.Count; index++)
            {
                var sample = samples[index];
                if (sample.Hypotheses.Length != planeCount || sample.Patch.Length != 25)
                {
                    throw new ArgumentException("All samples in a depth batch must have the same hypothesis count and 25 patch values.", nameof(samples));
                }

                if (screen)
                {
                    var start = sample.SupportWindowStart ?? -1;
                    if (start < -1 || start > planeCount - DepthSearchSample.SupportWindowSize)
                    {
                        throw new ArgumentOutOfRangeException(nameof(samples), "The support window extends outside the depth grid.");
                    }

                    jobs[jobLength + index] = start;
                }

                var job = jobs.AsSpan(index * 32, 32);
                var patch = sample.Patch.Span;
                var hypotheses = sample.Hypotheses.Span;
                job[0] = (float)relative.X;
                job[1] = (float)relative.Y;
                job[2] = (float)relative.Z;
                job[3] = (float)sample.Ray.X;
                job[4] = (float)sample.Ray.Y;
                job[5] = (float)sample.Ray.Z;
                job[6] = (float)sample.Norm;
                Pack(patch, job[7..]);

                if (!sharedPlanes || index == 0)
                {
                    Pack(hypotheses, depths.AsSpan(index * planeCount, planeCount));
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
                // Mode 0 shares planes, 1 supplies one row per sample, and 2
                // permits summarized output. Mode 3 appends one support
                // window offset per pixel to the usual packed jobs.
                var mode = screen ? 3 : reduce ? 2 : sharedPlanes ? 0 : 1;
                var result = MetalDepthNative.Calculate(handle, jobs, samples.Count, depths, planeCount, mode,
                    costs, slot, out gpu, error, error.Capacity);
                summarized = reduce && result == 2;
                if (result != 0 && !summarized)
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
            if (summarized)
            {
                written = samples.Count * DepthCostSummary.Stride(planeCount);
            }

            return written;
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
                Measurement("Depth cost readback", written * sizeof(float), "bytes");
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
