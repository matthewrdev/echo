using System.Buffers;
using System.Numerics;
using Echo.Storage.Pages;
using Echo.Storage.Resources;

namespace Echo.Tiling;

internal sealed class TileVertexMap : IDisposable
{
    private readonly int[]? indices;
    private readonly Dictionary<int, int>? sparse;
    private readonly PageMemoryReservation? reservation;

    public TileVertexMap(int count, WorkBuffers? work)
    {
        var capacity = Math.Max(16L, BitOperations.RoundUpToPowerOf2((uint)count));
        reservation = work?.TryReserveMemory(capacity * sizeof(int) + 128);
        if (work != null && reservation == null)
        {
            sparse = [];
            return;
        }

        try
        {
            indices = ArrayPool<int>.Shared.Rent(count);
            indices.AsSpan(0, count).Fill(-1);
        }
        catch
        {
            reservation?.Dispose();
            throw;
        }
    }

    public int GetOrAdd(int source, int next)
    {
        if (indices != null)
        {
            ref var index = ref indices[source];
            if (index < 0)
            {
                index = next;
            }

            return index;
        }

        if (!sparse!.TryGetValue(source, out var found))
        {
            sparse.Add(source, next);
            return next;
        }

        return found;
    }

    public void Dispose()
    {
        if (indices != null)
        {
            ArrayPool<int>.Shared.Return(indices);
        }

        reservation?.Dispose();
    }
}
