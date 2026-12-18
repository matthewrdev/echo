using Echo.Compute;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Volumes;

internal static class TetrahedralSurface
{
    private static void SetOffsets(Span<Grid> offsets)
    {
        ReadOnlySpan<Grid> corners = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0),
            new(0, 0, 1), new(1, 0, 1), new(1, 1, 1), new(0, 1, 1)];
        corners.CopyTo(offsets);
    }

    /// <summary>Extracts zero crossings by marching six consistently oriented tetrahedra per complete lattice cell.</summary>
    /// <seealso href="https://globals.ieice.org/en_transactions/information/10.1587/e74-d_1_214/_p">Doi and Koide (1991), tetrahedral isosurface extraction</seealso>
    public static Surface Extract(IReadOnlyDictionary<Grid, float> samples, double voxelSize, CancellationToken cancellation, WorkBuffers? work = null, Action<string>? progress = null, Action<OperationProgress>? operationProgress = null, IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto)
    {
        Span<Grid> offsets = stackalloc Grid[8];
        SetOffsets(offsets);
        // A cell has only 256 possible sign patterns. Resolve the six
        // tetrahedra once per pattern, including the first use of each edge.
        var patterns = new VolumeCellPattern?[256];
        var mesh = work?.Surface() ?? new Surface();
        var writer = new BufferedSurfaceGeometryWriter(mesh);
        using var scratch = work?.CreateScope(preferResident: true);
        var vertices = new BinaryHashIndex<VolumeEdge, int>(Math.Min(samples.Count, 262144), new VolumeEdgeRecordCodec(), new IntRecordCodec(), scratch, cancellation);
        Span<Grid> corners = stackalloc Grid[8];
        Span<int> indices = stackalloc int[28];
        Span<float> values = stackalloc float[8];
        operationProgress?.Invoke(new OperationProgress("Surface extraction", "Extracting the zero crossing surface…", 0, samples.Count, "lattice cells"));
        var completed = 0;
        using var acceleration = SparseVolumeCompute.Open(compute, backend, samples, cancellation, out var mask, VolumeCellBatch.Capacity);
        using var batches = new VolumeCellReader(samples.Keys, acceleration, backend, mask, cancellation);
        // Gather corners in parallel from the frozen field. Keep vertex creation
        // and face emission in lattice order, including the first owner of a weld.
        var knownField = samples is VolumeRunIndex or BinaryHashIndex<Grid, float> or Dictionary<Grid, float>;
        var gather = acceleration == null && knownField && samples.Count >= VolumeCellBatch.Capacity;
        const int capacity = VolumeCellBatch.Capacity;
        const int bytes = capacity * (8 * sizeof(float) + 1) + 256;
        using var reservation = gather ? work?.TryReserveMemory(bytes) : null;
        gather &= work == null || reservation != null;
        var resources = work?.Resources;
        using var lease = gather ? resources?.TryAcquire(new Echo.Resources.ResourceRequest(
            "Surface corner gathering", capacity, 0, MinimumItemsPerWorker: 512), cancellation) : null;
        var workers = lease?.Allocation.Workers ?? (resources == null ? Echo.Resources.ResourceSizing.Processors() : 1);
        gather &= workers > 1;
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = workers };
        var field = gather ? new float[capacity * 8] : Array.Empty<float>();
        var masks = gather ? new byte[capacity] : Array.Empty<byte>();
        while (batches.Read() is { } batch)
        {
            var keys = batch.Keys;
            var activeCells = batch.Records;
            var count = batch.Count;
            var accelerated = batch.Accelerated;
            var activeCount = batch.ActiveCount;
            completed += count;
            if (gather)
            {
                Gather(samples, keys, count, field, masks, options);
            }

            for (var cell = 0; cell < (accelerated ? activeCount : count); cell++)
            {
                if (gather && masks[cell] == 0)
                {
                    continue;
                }

                var key = accelerated ? new Grid(activeCells[cell * 12], activeCells[cell * 12 + 1], activeCells[cell * 12 + 2]) : keys[cell];
                cancellation.ThrowIfCancellationRequested();
                var complete = true;
                var signs = gather ? (int)masks[cell] : 0;
                for (var index = 0; index < 8; index++)
                {
                    var offset = offsets[index];
                    corners[index] = key.Add(offset.X, offset.Y, offset.Z);
                    if (gather)
                    {
                        values[index] = field[cell * 8 + index];
                        continue;
                    }

                    var found = accelerated;
                    if (accelerated)
                    {
                        values[index] = BitConverter.Int32BitsToSingle(activeCells[cell * 12 + 4 + index]);
                    }
                    else
                    {
                        found = samples.TryGetValue(corners[index], out values[index]);
                    }

                    if (!found || !float.IsFinite(values[index]))
                    {
                        complete = false;
                        break;
                    }

                    signs |= values[index] < 0 ? 1 << index : 0;
                }

                if (!complete || signs is 0 or 255)
                {
                    continue;
                }

                var pattern = patterns[signs] ??= new VolumeCellPattern(signs);
                for (var index = 0; index < pattern.Edges.Length; index++)
                {
                    var edge = pattern.Edges[index];
                    indices[index] = Vertex(writer, vertices, corners, values, edge.First, edge.Second, voxelSize);
                }

                foreach (var triangle in pattern.Triangles)
                {
                    var inside = corners[triangle.Inside];
                    var outside = corners[triangle.Outside];
                    var direction = new V3(outside.X - inside.X, outside.Y - inside.Y, outside.Z - inside.Z);
                    AddTriangle(writer, indices[triangle.A], indices[triangle.B], indices[triangle.C], direction, voxelSize);
                }
            }

            writer.Flush();
            var message = $"Extracting surface: {completed:N0}/{samples.Count:N0} lattice cells; {mesh.Faces.Count:N0} triangles…";
            if (operationProgress != null)
            {
                operationProgress(new OperationProgress("Surface extraction", message, completed, samples.Count, "lattice cells"));
            }
            else
            {
                progress?.Invoke(message);
            }
        }

        operationProgress?.Invoke(new OperationProgress("Surface extraction", $"Extracted {mesh.Faces.Count:N0} triangles.", samples.Count, samples.Count, "lattice cells"));
        return mesh;
    }

    private static void Gather(IReadOnlyDictionary<Grid, float> samples, Grid[] keys, int count,
        float[] values, byte[] masks, ParallelOptions options)
    {
        const int blockSize = 256;
        Parallel.For(0, (count + blockSize - 1) / blockSize, options, block =>
        {
            Span<Grid> offsets = stackalloc Grid[8];
            SetOffsets(offsets);
            // Plain dictionaries have inexpensive direct probes. Reserve the
            // cache for the bucket and record reads of the storage index.
            var direct = samples as Dictionary<Grid, float>;
            var bricks = direct != null ? default : new SparseCornerBlocks(stackalloc Grid[SparseCornerBlocks.Capacity],
                stackalloc ulong[SparseCornerBlocks.Capacity],
                stackalloc float[SparseCornerBlocks.Capacity * SparseCornerBlocks.Sites]);
            var end = Math.Min(count, (block + 1) * blockSize);
            for (var cell = block * blockSize; cell < end; cell++)
            {
                var key = keys[cell];
                var signs = 0;
                for (var corner = 0; corner < offsets.Length; corner++)
                {
                    var offset = offsets[corner];
                    var position = key.Add(offset.X, offset.Y, offset.Z);
                    var value = direct == null
                        ? bricks.Read(samples, position)
                        : direct.GetValueOrDefault(position, float.NaN);
                    if (!float.IsFinite(value))
                    {
                        signs = 0;
                        break;
                    }

                    values[cell * 8 + corner] = value;
                    signs |= value < 0 ? 1 << corner : 0;
                }

                masks[cell] = signs == 255 ? (byte)0 : (byte)signs;
            }
        });
    }

    private static int Vertex(BufferedSurfaceGeometryWriter writer, BinaryHashIndex<VolumeEdge, int> vertices,
        ReadOnlySpan<Grid> corners, ReadOnlySpan<float> values, int first, int second, double voxelSize)
    {
        var a = corners[first];
        var b = corners[second];
        var valueA = values[first];
        var valueB = values[second];
        // A nonzero crossing on the body diagonal belongs only to this cell.
        // The pattern already visits each edge once. Exact zeros must still
        // weld at their grid vertex across every incident edge and cell.
        var diagonal = (first == 0 && second == 6) || (first == 6 && second == 0);
        var shared = !diagonal || valueA == 0 || valueB == 0;
        if (shared)
        {
            var edge = valueA == 0 ? new VolumeEdge(a, 0) : valueB == 0 ? new VolumeEdge(b, 0) : EdgeBetween(a, b);
            if (!vertices.TryAdd(edge, writer.VertexCount, out var existing))
            {
                return existing;
            }
        }

        var fraction = (double)valueA / (valueA - valueB);
        return writer.AddVertex(new V3((a.X + (b.X - a.X) * fraction) * voxelSize,
            (a.Y + (b.Y - a.Y) * fraction) * voxelSize, (a.Z + (b.Z - a.Z) * fraction) * voxelSize));
    }

    // Both endpoints are corners of one cell. Each signed step is -1, 0 or 1,
    // so three balanced ternary digits encode the entire displacement. Choosing
    // its positive direction makes the key independent of the traversal order.
    internal static VolumeEdge EdgeBetween(Grid a, Grid b)
    {
        var direction = unchecked((b.X - a.X) * 9 + (b.Y - a.Y) * 3 + (b.Z - a.Z));
        return direction < 0 ? new VolumeEdge(b, -direction) : new VolumeEdge(a, direction);
    }

    private static void AddTriangle(BufferedSurfaceGeometryWriter writer, int a, int b, int c, V3 direction, double voxelSize)
    {
        var origin = writer.Vertex(a);
        var normal = (writer.Vertex(b) - origin).Cross(writer.Vertex(c) - origin);
        if (normal.Length <= voxelSize * voxelSize * 1e-12)
        {
            return;
        }

        writer.AddFace(normal.Dot(direction) >= 0 ? new SurfaceTriangleVertices(a, b, c) : new SurfaceTriangleVertices(a, c, b));
    }
}
