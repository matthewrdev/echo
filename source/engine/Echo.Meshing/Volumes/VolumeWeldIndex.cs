using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Volumes;

// Each cell visits a crossing once. An axis edge belongs to at most four
// cells and a face diagonal to two. Retire the weld after the last use,
// regardless of cell order. Incomplete neighbourhoods can remain live.
internal sealed class VolumeWeldIndex
{
    private readonly VolumeWeld[] slots;
    private readonly BinaryHashIndex<VolumeEdge, int> overflow;

    public VolumeWeldIndex(int samples, int capacity, WorkBuffers? scratch, CancellationToken cancellation)
    {
        slots = new VolumeWeld[capacity];
        var expected = Math.Min(samples, capacity == 0 ? 262144 : capacity);
        overflow = new BinaryHashIndex<VolumeEdge, int>(expected, new VolumeEdgeRecordCodec(), new IntRecordCodec(), scratch, cancellation);
    }

    public bool TryAdd(VolumeEdge edge, int index, out int existing)
    {
        // An exact zero is shared by many distinct edges at a lattice point.
        if (edge.Direction == 0 || slots.Length == 0)
        {
            return overflow.TryAdd(edge, index, out existing);
        }

        var hash = edge.GetHashCode();
        ref var slot = ref slots[(hash ^ (hash >>> 16)) & (slots.Length - 1)];
        if (slot.Remaining != 0 && slot.Edge == edge)
        {
            slot.Remaining--;
            existing = slot.Index;
            return false;
        }

        // Only collisions need permanent storage. Keep the flag even after
        // retiring the current occupant so a late neighbour finds its weld.
        if (slot.Spilled && overflow.TryGetValue(edge, out existing))
        {
            return false;
        }

        if (slot.Remaining != 0)
        {
            overflow.Add(slot.Edge, slot.Index);
            slot.Spilled = true;
        }

        slot.Edge = edge;
        slot.Index = index;
        slot.Remaining = edge.Direction is 1 or 3 or 9 ? (byte)3 : (byte)1;
        existing = default;
        return true;
    }
}
