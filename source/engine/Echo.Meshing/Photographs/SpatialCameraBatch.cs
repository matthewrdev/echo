using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Storage.Pages;
using Echo.Storage.Resources;

namespace Echo.Meshing.Photographs;

internal sealed class SpatialCameraBatch : IDisposable
{
    private readonly PageMemoryReservation? reservation;
    private readonly int[] faceIndices;
    private readonly int[] cameras;
    private readonly int[] offsets;

    public SpatialCameraBatch(int faces, int views, WorkBuffers? work, bool direct = false)
    {
        // Budget candidate pairs separately. A sparse camera list can fill
        // thousands of faces without allocating a faces-by-all-views matrix.
        var stage = work?.Resources;
        var budget = stage == null ? 32L << 20 : stage.AvailableBytes / 8;
        var batchSize = Math.Min(faces, Math.Max(1, Echo.Resources.ResourceSizing.Batch(faces, budget / 4, direct ? 8 : 128,
            stage == null ? 8192 : 32768)));
        var candidates = Echo.Resources.ResourceSizing.Batch((long)batchSize * views, budget - budget / 4,
            direct ? 4 : 88, stage == null ? 262144 : 1048576);
        var capacity = faces == 0 ? 0 : Math.Max(views, candidates);
        reservation = Reserve(work, views, ref batchSize, ref capacity, direct);
        stage?.Measure("Photographic batch", batchSize, "faces");
        stage?.Measure("Photographic candidate capacity", capacity, "pairs");
        faceIndices = new int[batchSize];
        cameras = new int[capacity];
        offsets = new int[batchSize + 1];
    }

    public int[] Faces => faceIndices;
    public int[] Cameras => cameras;
    public int[] Offsets => offsets;

    public void Visit(SurfaceTriangleIndex visibility, IReadOnlyList<DepthView> views, int[] selected, bool fallback,
        IReadOnlyList<bool>? inferredFaces, CancellationToken cancellation, Action<int> evaluate)
    {
        var count = 0;
        SpatialCameraTraversal.Visit(visibility, views, cancellation, (node, visible) =>
        {
            for (var position = node.Start; position < node.Start + node.Count; position++)
            {
                var face = visibility.Order[position];
                var skip = fallback && (selected[face] >= 0 || inferredFaces?[face] == true);
                if (skip)
                {
                    continue;
                }

                if (count == faceIndices.Length || visible.Count > cameras.Length - offsets[count])
                {
                    evaluate(count);
                    count = 0;
                }

                faceIndices[count] = face;
                visible.CopyTo(cameras, offsets[count]);
                offsets[count + 1] = offsets[count] + visible.Count;
                count++;
            }
        });
        if (count > 0)
        {
            evaluate(count);
        }
    }

    public void Dispose() => reservation?.Dispose();

    private PageMemoryReservation? Reserve(WorkBuffers? work, int views, ref int faces, ref int slots, bool direct)
    {
        if (work == null || faces == 0)
        {
            return null;
        }

        while (true)
        {
            var bytes = direct ? faces * 8L + slots * 4L : faces * 128L + slots * 88L;
            var reservation = work.TryReserveMemory(bytes);
            var minimum = faces == 1 && slots <= views;
            if (reservation != null || minimum)
            {
                return reservation;
            }

            faces = Math.Max(1, faces / 2);
            slots = Math.Max(views, slots / 2);
        }
    }
}
