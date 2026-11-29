using System.Buffers;
using System.Numerics;
using Echo.Compute;
using Echo.Models;

namespace Echo.Tiling;

public sealed class TileBoundaryDetector : ITileBoundaryDetector
{
    private readonly IComputeService compute;

    public TileBoundaryDetector(IComputeService compute)
    {
        this.compute = compute;
    }

    public void Mark(Surface surface, Span<bool> locked, ComputeBackend backend,
        CancellationToken cancellation, Action<OperationProgress>? progress)
    {
        if (locked.Length != surface.Vertices.Count)
        {
            throw new ArgumentException("Expected one boundary flag per vertex.", nameof(locked));
        }

        cancellation.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(backend))
        {
            throw new ArgumentOutOfRangeException(nameof(backend));
        }
        var useMetal = backend == ComputeBackend.Metal || backend == ComputeBackend.Auto && surface.Faces.Count >= 65536;
        if (useMetal)
        {
            try
            {
                if (TryMarkMetal(surface, locked, backend, cancellation, progress))
                {
                    return;
                }
            }
            catch (ComputeException) when (backend == ComputeBackend.Auto)
            {
                progress?.Invoke(new OperationProgress("Find tile boundaries", "Metal was unavailable; continuing boundary detection on the CPU."));
            }
        }

        TileGeometry.BoundaryVertices(surface, locked, cancellation, progress);
    }

    private bool TryMarkMetal(Surface surface, Span<bool> locked, ComputeBackend backend,
        CancellationToken cancellation, Action<OperationProgress>? progress)
    {
        var count = surface.Faces.Count;
        if (count == 0)
        {
            locked.Clear();
            return true;
        }

        // At most three distinct edges per triangle; <=75% occupancy guarantees
        // termination even for disconnected or non-manifold triangle soups.
        var capacity = BitOperations.RoundUpToPowerOf2((ulong)count * 4);
        var bytes = capacity * 8 + (ulong)count * 12 + (ulong)locked.Length * 4;
        var addressable = capacity <= int.MaxValue / 4 && count <= int.MaxValue / 12;
        if (!addressable || !compute.CanAllocate((long)bytes, backend))
        {
            if (backend == ComputeBackend.Metal)
            {
                throw new ComputeException("LOD boundary buffers exceed the Metal memory or dispatch limit.");
            }

            return false;
        }

        using var session = compute.Open(backend, cancellation);
        if (session == null)
        {
            return false;
        }

        var tableSize = (int)capacity;
        var values = ArrayPool<int>.Shared.Rent(Math.Max(count * 3, locked.Length));
        try
        {
            progress?.Invoke(new OperationProgress("Metal tile boundaries", "Uploading triangle connectivity for exact integer boundary detection…", 0, count, "triangles"));
            for (var index = 0; index < count; index++)
            {
                if ((index & 16383) == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                var face = surface.Faces[index];
                var validVertices = (uint)face[0] < (uint)locked.Length
                    && (uint)face[1] < (uint)locked.Length && (uint)face[2] < (uint)locked.Length;
                if (!validVertices)
                {
                    throw new ArgumentException("A tile triangle references a missing vertex.", nameof(surface));
                }

                values[index * 3] = face[0];
                values[index * 3 + 1] = face[1];
                values[index * 3 + 2] = face[2];
            }

            session.Upload<int>(0, values.AsSpan(0, count * 3));
            session.Allocate(1, tableSize * 4);
            session.Allocate(2, tableSize * 4);
            session.Allocate(3, locked.Length * 4);
            Span<int> parameters = stackalloc int[] { count, tableSize, locked.Length };
            session.Dispatch(ComputeKernel.LodBoundaryClear, Math.Max(tableSize, locked.Length), parameters);
            session.Dispatch(ComputeKernel.LodBoundaryCount, count * 3, parameters);
            session.Dispatch(ComputeKernel.LodBoundaryMark, tableSize, parameters);
            session.Read<int>(3, values.AsSpan(0, locked.Length));
            cancellation.ThrowIfCancellationRequested();
            for (var index = 0; index < locked.Length; index++)
            {
                locked[index] = values[index] != 0;
            }

            progress?.Invoke(new OperationProgress("Metal tile boundaries", "Completed exact integer boundary detection on Metal.", count, count, "triangles"));
            return true;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(values);
        }
    }
}
