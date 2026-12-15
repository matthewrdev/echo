using System.Buffers;
using System.Runtime.ExceptionServices;
using Echo.Compute;
using Echo.Geometry;
using Echo.Models;

namespace Echo.DenseCloud;

// Per-build storage. Slot zero always holds the reference map so the existing
// kernel and its floating-point arithmetic remain unchanged.
internal sealed class CloudSupportWorkspace : IDisposable
{
    private readonly IComputeService? compute;
    private readonly Settings settings;
    private readonly int maximumSamples;
    private readonly int capacity;
    private readonly Dictionary<DepthMap, int> resident = [];
    private readonly HashSet<DepthMap> required = [];
    private readonly DepthMap?[] maps;
    private readonly long[] used;
    private readonly float[] metadata;
    private int[] support = [];
    private IComputeSession? session;
    private long generation;
    private bool pending;
    private bool pendingRead;
    private int pendingSamples;
    private int[]? pendingSupport;
    private ExceptionDispatchInfo? pendingFailure;

    public CloudSupportWorkspace(IComputeService? compute, Settings settings, IReadOnlyList<DepthView> views)
    {
        this.compute = compute;
        this.settings = settings;
        maximumSamples = views.Count == 0 ? 0 : views.Max(view => view.Map.SampleCount);
        var budget = compute == null ? 0 : Math.Min(compute.MaximumBufferBytes, compute.MemoryBudgetBytes / 2) / sizeof(float);
        capacity = maximumSamples == 0 ? 0 : (int)Math.Max(0, Math.Min(views.Count, budget / maximumSamples - 1));
        maps = new DepthMap?[capacity];
        used = new long[capacity];
        metadata = new float[(Math.Min(views.Count, Math.Max(0, settings.CloudNeighbours)) + 1) * 24];
    }

    public int[]? Calculate(DepthView reference, DepthView[] neighbours, CancellationToken cancellation)
    {
        Begin(reference, neighbours, cancellation);
        return Complete(cancellation);
    }

    // Only one image may be in flight. Begin never writes the managed support
    // buffer, which remains owned by the CPU until the next Complete call.
    public void Begin(DepthView reference, DepthView[] neighbours, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (pending)
        {
            throw new InvalidOperationException("Consume the previous cloud support result before starting another image.");
        }

        pending = true;
        pendingSamples = reference.Map.SampleCount;
        try
        {
            if (capacity < neighbours.Length || capacity == 0)
            {
                ReleaseSession();
                pendingSupport = CloudSupportCompute.TryCalculate(compute, reference, neighbours, settings, cancellation);
                return;
            }

            if (session == null)
            {
                session = compute?.Open(settings.ComputeBackend, cancellation);
                if (session == null)
                {
                    return;
                }

                session.Allocate(1, checked((capacity + 1) * maximumSamples * sizeof(float)));
                session.Allocate(3, checked(maximumSamples * sizeof(int)));
                if (support.Length == 0)
                {
                    support = new int[maximumSamples];
                }
            }

            generation++;
            required.Clear();
            foreach (var neighbour in neighbours)
            {
                required.Add(neighbour.Map);
            }

            Upload(reference.Map, 0, cancellation);
            WriteMetadata(reference, reference.Centre, 0, 0);
            for (var index = 0; index < neighbours.Length; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var view = neighbours[index];
                if (!resident.TryGetValue(view.Map, out var slot))
                {
                    slot = FindSlot();
                    if (maps[slot] is { } previous)
                    {
                        resident.Remove(previous);
                    }

                    Upload(view.Map, (slot + 1) * maximumSamples, cancellation);
                    maps[slot] = view.Map;
                    resident.Add(view.Map, slot);
                }

                used[slot] = generation;
                WriteMetadata(view, reference.Centre, index + 1, (slot + 1) * maximumSamples);
            }

            session.Upload<float>(0, metadata.AsSpan(0, (neighbours.Length + 1) * 24));
            var sine = Math.Sin(settings.CloudMinimumParallaxDegrees * Math.PI / 180);
            session.Upload<float>(2, [(float)settings.CloudDepthTolerance, (float)settings.CloudReprojectionTolerancePixels, (float)(sine * sine)]);
            session.Dispatch(ComputeKernel.CloudSupport, reference.Map.SampleCount, [neighbours.Length + 1]);
            pendingRead = true;
            if (session is IComputeStreamingSession { SupportsStreaming: true } streaming)
            {
                streaming.Submit();
            }
        }
        catch (ComputeException) when (settings.ComputeBackend == ComputeBackend.Auto)
        {
            ReleaseSession();
            pendingRead = false;
        }
        catch (OperationCanceledException)
        {
            ReleaseSession();
            ResetPending();
            throw;
        }
        catch (Exception error)
        {
            ReleaseSession();
            pendingRead = false;
            // Report a prefetched image's failure at its original position in
            // the image sequence, after the current CPU image has completed.
            pendingFailure = ExceptionDispatchInfo.Capture(error);
        }
    }

    public int[]? Complete(CancellationToken cancellation)
    {
        if (!pending)
        {
            throw new InvalidOperationException("No cloud support result is pending.");
        }

        try
        {
            cancellation.ThrowIfCancellationRequested();
            pendingFailure?.Throw();
            if (!pendingRead)
            {
                return pendingSupport;
            }

            session!.Read<int>(3, support.AsSpan(0, pendingSamples));
            cancellation.ThrowIfCancellationRequested();
            return support;
        }
        catch (ComputeException) when (settings.ComputeBackend == ComputeBackend.Auto)
        {
            ReleaseSession();
            return null;
        }
        catch
        {
            ReleaseSession();
            throw;
        }
        finally
        {
            ResetPending();
        }
    }

    private void ResetPending()
    {
        pending = false;
        pendingRead = false;
        pendingSamples = 0;
        pendingSupport = null;
        pendingFailure = null;
    }

    private int FindSlot()
    {
        var selected = -1;
        for (var slot = 0; slot < maps.Length; slot++)
        {
            if (maps[slot] == null)
            {
                return slot;
            }

            if (!required.Contains(maps[slot]!) && (selected < 0 || used[slot] < used[selected]))
            {
                selected = slot;
            }
        }

        return selected >= 0 ? selected : throw new InvalidOperationException("Depth residency exceeded its planned capacity.");
    }

    private void Upload(DepthMap map, int offset, CancellationToken cancellation)
    {
        var buffer = ArrayPool<float>.Shared.Rent(65536);
        try
        {
            for (var first = 0; first < map.SampleCount; first += buffer.Length)
            {
                cancellation.ThrowIfCancellationRequested();
                var count = Math.Min(buffer.Length, map.SampleCount - first);
                if (map.Samples == null)
                {
                    session!.UploadRange<float>(1, offset + first, map.Depth.AsSpan(first, count));
                }
                else
                {
                    map.ReadDepth(first, buffer.AsSpan(0, count));
                    session!.UploadRange<float>(1, offset + first, buffer.AsSpan(0, count));
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer);
        }
    }

    private void WriteMetadata(DepthView view, V3 origin, int index, int offset)
    {
        var data = metadata.AsSpan(index * 24, 24);
        data.Clear();
        data[0] = (float)(view.Centre.X - origin.X);
        data[1] = (float)(view.Centre.Y - origin.Y);
        data[2] = (float)(view.Centre.Z - origin.Z);
        data[3] = (float)view.Focal;
        for (var axis = 0; axis < 9; axis++)
        {
            data[4 + axis] = (float)view.Inverse[axis];
        }

        data[13] = view.Map.Width;
        data[14] = view.Map.Height;
        data[15] = BitConverter.Int32BitsToSingle(offset);
    }

    private void ReleaseSession()
    {
        session?.Dispose();
        session = null;
        resident.Clear();
        Array.Clear(maps);
    }

    public void Dispose()
    {
        ReleaseSession();
        ResetPending();
    }
}
