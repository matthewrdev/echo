using Echo.Storage.Pages;
using Echo.Storage.Resources;

namespace Echo.Fusion;

internal sealed class FusionIntervalMemory : IDisposable
{
    private readonly WorkBuffers? work;
    private readonly List<PageMemoryReservation> reservations = [];
    private readonly int maximum;
    private int capacity;

    public FusionIntervalMemory(WorkBuffers? work, int maximum)
    {
        this.work = work;
        this.maximum = maximum;
    }

    public bool EnsureCapacity(List<FusionVoxelRun> runs)
    {
        if (runs.Count < capacity)
        {
            return true;
        }

        if (capacity == maximum)
        {
            return false;
        }

        var next = (int)Math.Min(maximum, Math.Max(4096L, capacity * 2L));
        // Include run storage, sort order, union roots, rows, and component
        // counts. Grow the reservation with observed complexity, not voxel count.
        var reservation = work?.TryReserveMemory((next - capacity) * 100L);
        if (work != null && reservation == null)
        {
            return false;
        }

        if (reservation != null)
        {
            reservations.Add(reservation);
        }

        runs.Capacity = next;
        capacity = next;
        return true;
    }

    public void Dispose()
    {
        foreach (var reservation in reservations)
        {
            reservation.Dispose();
        }
    }
}
