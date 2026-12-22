using System.Buffers;
using Echo.Compute;
using Echo.Geometry;
using Echo.Models;

namespace Echo.Fusion;

internal sealed class FusionCompute : IDisposable
{
    private readonly IComputeSession session;
    private readonly float[] jobs;
    private readonly float[] values;
    private readonly float[] metadata;
    private FusionDepthWindow[] residentWindows = [];
    private readonly List<FusionResidentBank> residentBanks = [];
    private readonly int residentBankCapacity;
    private readonly IComputeStreamingSession? bindings;
    private readonly IComputeStreamingSession? streaming;
    private int tileIndex;
    private bool compactionUseful = true;
    private bool first;
    private bool disposed;

    public FusionCompute(IComputeSession session, FusionIntegrationPlan plan, int viewCount)
    {
        this.session = session;
        residentBankCapacity = plan.ResidentBankCapacity;
        bindings = session is IComputeStreamingSession { SupportsStreaming: true } bound ? bound : null;
        streaming = session as IComputeStreamingSession;
        if (streaming?.SupportsStreaming != true || plan.BatchCapacity < 4096)
        {
            streaming = null;
        }

        metadata = new float[Math.Max(128, viewCount) * 24];
        session.Allocate(0, metadata.Length * sizeof(float));
        if (plan.ResidentDepthCount == 0)
        {
            session.Allocate(1, checked(plan.DepthCapacity * sizeof(float)));
        }
        session.Allocate(2, checked(plan.BatchCapacity * 4 * sizeof(float)));
        session.Allocate(3, checked(plan.BatchCapacity * 4 * sizeof(float)));
        session.Allocate(4, 3 * sizeof(float));
        if (streaming != null && plan.ResidentDepthCount == 0)
        {
            session.Allocate(5, metadata.Length * sizeof(float));
            session.Allocate(6, checked(plan.DepthCapacity * sizeof(float)));
        }

        jobs = ArrayPool<float>.Shared.Rent(plan.BatchCapacity * 4);
        try
        {
            values = ArrayPool<float>.Shared.Rent(plan.BatchCapacity * 4);
        }
        catch
        {
            ArrayPool<float>.Shared.Return(jobs);
            throw;
        }
    }

    public void Begin(ReadOnlySpan<Grid> cells, double voxel, V3 origin, double tolerance, bool requireLocalSupport)
    {
        first = true;
        tileIndex = 0;
        for (var index = 0; index < cells.Length; index++)
        {
            var key = cells[index];
            jobs[index * 4] = (float)(key.X * voxel - origin.X);
            jobs[index * 4 + 1] = (float)(key.Y * voxel - origin.Y);
            jobs[index * 4 + 2] = (float)(key.Z * voxel - origin.Z);
            jobs[index * 4 + 3] = 0;
        }

        session.Upload<float>(2, jobs.AsSpan(0, cells.Length * 4));
        var supportScale = requireLocalSupport ? (float)FusionDepthUncertainty.LocalSupport(1) : 0f;
        session.Upload<float>(4, [(float)tolerance, (float)voxel, supportScale]);
    }

    public void Add(FusionDepthTiles tiles, V3 origin, int count)
    {
        WriteMetadata(tiles.Windows.AsSpan(0, tiles.Count), origin);
        var alternate = streaming != null && (tileIndex++ & 1) != 0;
        session.Upload<float>(alternate ? 5 : 0, metadata.AsSpan(0, tiles.Count * 24));
        session.Upload<float>(alternate ? 6 : 1, tiles.Depths.AsSpan(0, tiles.Length));
        if (streaming != null)
        {
            streaming.DispatchBound(ComputeKernel.FusionIntegrate, count, [tiles.Count, first ? 1 : 0],
                alternate ? [5, 6, 2, 3, 4] : [0, 1, 2, 3, 4]);
            streaming.Submit();
        }
        else
        {
            session.Dispatch(ComputeKernel.FusionIntegrate, count, [tiles.Count, first ? 1 : 0]);
        }

        first = false;
    }

    public bool HasResidentDepths => residentWindows.Length > 0;

    public void LoadResidentDepths(IReadOnlyList<DepthView> views, Memory<float> staging,
        int workers, CancellationToken cancellation, Action<int, int>? progress)
    {
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
        residentWindows = new FusionDepthWindow[views.Count];
        var firstView = 0;
        var offset = 0;
        for (var index = 0; index < views.Count; index++)
        {
            var view = views[index];
            if (view.Map.SampleCount > residentBankCapacity)
            {
                throw new ComputeException("A resident depth map exceeds the bank capacity.");
            }

            if (offset > residentBankCapacity - view.Map.SampleCount)
            {
                AddResidentBank(firstView, index - firstView, offset);
                firstView = index;
                offset = 0;
            }

            residentWindows[index] = new FusionDepthWindow(view,
                new FusionDepthRegion(0, 0, view.Map.Width, view.Map.Height), offset);
            offset += view.Map.SampleCount;
        }

        if (offset > 0)
        {
            AddResidentBank(firstView, views.Count - firstView, offset);
        }

        foreach (var bank in residentBanks)
        {
            if (bank.MetadataSlot != 0)
            {
                session.Allocate(bank.MetadataSlot, checked(bank.ViewCount * 24 * sizeof(float)));
            }

            session.Allocate(bank.Slot, checked(bank.SampleCount * sizeof(float)));
            for (var index = bank.FirstView; index < bank.FirstView + bank.ViewCount; index++)
            {
                var window = residentWindows[index];
                var map = window.View.Map;
                for (var start = 0; start < map.SampleCount; start += staging.Length)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var count = Math.Min(staging.Length, map.SampleCount - start);
                    if (map.Samples is ExcludedDepthSamples cropped && workers > 1)
                    {
                        cropped.ReadCroppedBlock(start, staging[..count], options);
                    }
                    else
                    {
                        map.ReadDepth(start, staging.Span[..count]);
                    }

                    session.UploadRange<float>(bank.Slot, window.Offset + start, staging.Span[..count]);
                }

                progress?.Invoke(index + 1, views.Count);
            }
        }
    }

    private void AddResidentBank(int firstView, int viewCount, int sampleCount)
    {
        if (residentBanks.Count > 0 && bindings == null)
        {
            throw new ComputeException("Resident depth banks require explicit compute buffer bindings.");
        }

        // Keep a metadata buffer beside each depth bank. Reusing slot zero
        // would force Metal to finish the preceding dispatch before upload.
        // Slots two through four hold the jobs, accumulators and settings.
        var slot = residentBanks.Count == 0 ? 1 : residentBanks.Count * 2 + 4;
        residentBanks.Add(new FusionResidentBank(slot, firstView, viewCount, sampleCount));
    }

    public void AddResident(FusionBounds bounds, V3 origin, int count)
    {
        foreach (var bank in residentBanks)
        {
            var selected = 0;
            foreach (var window in residentWindows.AsSpan(bank.FirstView, bank.ViewCount))
            {
                var region = FusionDepthProjection.Project(window.View, bounds, origin);
                if (region.Width < 2 || region.Height < 2)
                {
                    continue;
                }

                WriteMetadata(new ReadOnlySpan<FusionDepthWindow>(in window), origin, selected++);
            }

            if (selected == 0)
            {
                continue;
            }

            session.Upload<float>(bank.MetadataSlot, metadata.AsSpan(0, selected * 24));
            if (residentBanks.Count > 1)
            {
                bindings!.DispatchBound(ComputeKernel.FusionIntegrate, count, [selected, first ? 1 : 0], [bank.MetadataSlot, bank.Slot, 2, 3, 4]);
            }
            else
            {
                session.Dispatch(ComputeKernel.FusionIntegrate, count, [selected, 1]);
            }

            first = false;
        }
    }

    private void WriteMetadata(ReadOnlySpan<FusionDepthWindow> windows, V3 origin, int start = 0)
    {
        for (var index = 0; index < windows.Length; index++)
        {
            var window = windows[index];
            var view = window.View;
            var data = metadata.AsSpan((start + index) * 24, 24);
            data.Clear();
            data[0] = (float)(view.Centre.X - origin.X);
            data[1] = (float)(view.Centre.Y - origin.Y);
            data[2] = (float)(view.Centre.Z - origin.Z);
            data[3] = (float)view.Focal;
            for (var component = 0; component < 9; component++)
            {
                data[4 + component] = (float)view.Inverse[component];
            }

            data[13] = view.Map.Width;
            data[14] = view.Map.Height;
            data[15] = BitConverter.Int32BitsToSingle(window.Offset);
            data[16] = window.Region.Left;
            data[17] = window.Region.Top;
            data[18] = window.Region.Width;
            data[19] = window.Region.Height;
        }
    }

    public int Finish(ReadOnlySpan<Grid> cells, Span<VolumeSample> output, CancellationToken cancellation)
    {
        if (first)
        {
            return 0;
        }

        var compacted = false;
        var readCount = cells.Length;
        // Small batches cost less to compact on CPU. Dense batches keep the
        // direct read path; sparse batches transfer only retained records.
        if (cells.Length >= 65536 && compactionUseful && residentBanks.Count <= 1)
        {
            var groups = (cells.Length + 255) / 256;
            session.Allocate(5, groups * sizeof(int));
            session.Allocate(7, sizeof(int));
            session.Allocate(6, cells.Length * 4 * sizeof(float));
            session.Dispatch(ComputeKernel.FusionRetainedCounts, cells.Length, [cells.Length]);
            session.Dispatch(ComputeKernel.FusionRetainedOffsets, 1, [groups]);
            session.Dispatch(ComputeKernel.FusionCompactResults, cells.Length, [cells.Length]);
            Span<int> retainedCount = stackalloc int[1];
            session.Read<int>(7, retainedCount);
            if (retainedCount[0] < 0 || retainedCount[0] > cells.Length)
            {
                throw new ComputeException("Invalid retained fusion sample count.");
            }

            if (retainedCount[0] == 0)
            {
                compactionUseful = true;
                return 0;
            }

            if (retainedCount[0] < cells.Length * 3 / 4)
            {
                compacted = true;
                readCount = retainedCount[0];
            }
        }

        session.Read<float>(compacted ? 6 : 3, values.AsSpan(0, readCount * 4));
        var retained = 0;
        for (var index = 0; index < readCount; index++)
        {
            if (index % 4096 == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            var support = (int)values[index * 4 + 2];
            if (support >= 2)
            {
                var key = cells[compacted ? BitConverter.SingleToInt32Bits(values[index * 4 + 3]) : index];
                output[retained++] = new VolumeSample
                {
                    X = key.X,
                    Y = key.Y,
                    Z = key.Z,
                    Distance = values[index * 4] / values[index * 4 + 1],
                    Views = support
                };
            }
        }

        compactionUseful = retained < cells.Length * 3 / 4;
        return retained;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        ArrayPool<float>.Shared.Return(jobs);
        ArrayPool<float>.Shared.Return(values);
    }
}
