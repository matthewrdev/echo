using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Geometry;

// A fixed-topology BVH whose leaf bounds follow committed geometry changes.
// Queries read current triangles, never stale copies of moved vertices.
public sealed class MutableTriangleIndex : IDisposable
{
    private const int LeafCapacity = 6;
    private readonly ITriangleGeometrySource source;
    private readonly WorkBuffers? scratch;
    private readonly IList<int> order;
    private readonly IList<int> leaves;
    private readonly PooledBuffer<int>? leafBuffer;
    private readonly IList<TriangleCollisionNode> nodes;
    private readonly HashSet<int> updatedLeaves = [];

    public MutableTriangleIndex(ITriangleGeometrySource source, CancellationToken cancellation, WorkBuffers? work = null,
        Action<int>? progress = null)
        : this(source, cancellation, work, progress, false)
    {
    }

    public MutableTriangleIndex(ITriangleGeometrySource source, CancellationToken cancellation, WorkBuffers? work,
        Action<int>? progress, bool sparseEdits)
    {
        this.source = source;
        scratch = work?.CreateScope(preferResident: true);
        order = scratch?.List(new IntRecordCodec()) ?? new List<int>();
        leafBuffer = scratch == null ? new PooledBuffer<int>(source.Count, -1) : null;
        leaves = scratch?.Filled(source.Count, -1, new IntRecordCodec(), cancellation)
            ?? leafBuffer!;
        nodes = scratch?.List(new TriangleCollisionNodeCodec()) ?? new List<TriangleCollisionNode>();
        try
        {
            var minimum = new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            var maximum = minimum * -1;
            for (var face = 0; face < source.Count; face++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (source.Read(face) is { } triangle)
                {
                    order.Add(face);
                    if (sparseEdits)
                    {
                        Include(triangle.Minimum, triangle.Maximum, ref minimum, ref maximum);
                    }
                }
            }

            if (order.Count == 0)
            {
                return;
            }

            nodes.Add(default);
            using var buildWork = scratch?.CreateScope(preferResident: true);
            // For sparse edits, build once in spatial order instead of decoding
            // every face twice at every tree level. Missing faces require the
            // regular path so their leaf slots retain the absent sentinel.
            if (sparseEdits && order.Count == source.Count)
            {
                TriangleMortonOrder.Sort(source, order, leaves, minimum, maximum, buildWork, cancellation);
                var completed = 0;
                Build(0, -1, 0, order.Count, null, null, cancellation, progress, ref completed);
                return;
            }

            using var centreBuffer = buildWork == null ? new PooledBuffer<double>(order.Count) : null;
            IList<double> centres = buildWork?.Filled(order.Count, 0d, new DoubleRecordCodec(), cancellation)
                ?? centreBuffer!;

            var indexed = 0;
            const int capacity = 8192;
            var bytes = (long)Unsafe.SizeOf<CollisionBuildTriangle>() * capacity + 128;
            using var reservation = order.Count > 512 ? buildWork?.TryReserveMemory(bytes) : null;
            var limit = buildWork == null || reservation != null ? capacity : 512;
            using var cache = new PooledBuffer<CollisionBuildTriangle>(Math.Min(order.Count, limit));
            Build(0, -1, 0, order.Count, centres, cache, cancellation, progress, ref indexed);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public bool Intersects(TriangleGeometry triangle, IReadOnlySet<int> excluded)
        => IntersectingFace(triangle, excluded) >= 0;

    public int IntersectingFace(TriangleGeometry triangle, IReadOnlySet<int> excluded)
        => nodes.Count == 0 ? -1 : FindIntersection(0, new PreparedTriangle(triangle), triangle.Minimum, triangle.Maximum, excluded, -1);

    // Validation needs exactly one exclusion. Prepare the query once and
    // carry its face ID through the traversal without a mutable hash set.
    public bool IntersectsFace(int face)
    {
        if (nodes.Count == 0 || source.Read(face) is not { } triangle)
        {
            return false;
        }

        return FindIntersection(0, new PreparedTriangle(triangle), triangle.Minimum, triangle.Maximum, null, face) >= 0;
    }

    // Adjacent faces move together. Search their combined bounds once, then
    // test each overlapping pair using the same narrow-phase predicate.
    public bool IntersectsAny(ReadOnlySpan<TriangleGeometry> triangles, IReadOnlySet<int> excluded)
    {
        if (nodes.Count == 0 || triangles.IsEmpty)
        {
            return false;
        }

        if (triangles.Length > 16)
        {
            foreach (var triangle in triangles)
            {
                if (Intersects(triangle, excluded))
                {
                    return true;
                }
            }

            return false;
        }

        Span<PreparedTriangle> prepared = stackalloc PreparedTriangle[triangles.Length];
        for (var index = 0; index < triangles.Length; index++)
        {
            prepared[index] = new PreparedTriangle(triangles[index]);
        }

        return IntersectsAny(prepared, excluded);
    }

    public bool IntersectsAny(ReadOnlySpan<PreparedTriangle> triangles, IReadOnlySet<int> excluded)
    {
        if (nodes.Count == 0 || triangles.IsEmpty)
        {
            return false;
        }

        if (triangles.Length > 16)
        {
            foreach (ref readonly var triangle in triangles)
            {
                if (Intersects(triangle.Geometry, excluded))
                {
                    return true;
                }
            }

            return false;
        }

        Span<V3> lows = stackalloc V3[triangles.Length];
        Span<V3> highs = stackalloc V3[triangles.Length];
        var minimum = triangles[0].Geometry.Minimum;
        var maximum = triangles[0].Geometry.Maximum;
        for (var index = 0; index < triangles.Length; index++)
        {
            lows[index] = triangles[index].Geometry.Minimum;
            highs[index] = triangles[index].Geometry.Maximum;
            Include(lows[index], highs[index], ref minimum, ref maximum);
        }

        // At most 14 quarter splits for an int-sized input, followed by
        // at most two binary splits. Each quarter split defers three siblings.
        Span<int> pending = stackalloc int[48];
        pending[0] = 0;
        var count = 1;
        while (count > 0)
        {
            var node = nodes[pending[--count]];
            if (!Overlaps(minimum, maximum, node.Minimum, node.Maximum))
            {
                continue;
            }

            if (!node.IsLeaf)
            {
                for (var child = node.Start + node.ChildCount - 1; child >= node.Start; child--)
                {
                    pending[count++] = child;
                }

                continue;
            }

            var rejected = CollisionLeafMask.Reject(node, minimum, maximum);
            for (var offset = node.Start; offset < node.Start + node.Count; offset++, rejected >>= 8)
            {
                if ((rejected & 255) != 0)
                {
                    continue;
                }

                var face = order[offset];
                if (excluded.Contains(face) || source.Read(face) is not { } other)
                {
                    continue;
                }

                var low = other.Minimum;
                var high = other.Maximum;
                if (!Overlaps(minimum, maximum, low, high))
                {
                    continue;
                }

                var prepared = default(PreparedTriangle);
                var ready = false;
                for (var index = 0; index < triangles.Length; index++)
                {
                    if (!Overlaps(lows[index], highs[index], low, high))
                    {
                        continue;
                    }

                    if (!ready)
                    {
                        prepared = new PreparedTriangle(other);
                        ready = true;
                    }

                    if (TriangleGeometryIntersection.Intersects(triangles[index], prepared))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public bool HasIntersections(CancellationToken cancellation)
    {
        for (var face = 0; face < source.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (IntersectsFace(face))
            {
                return true;
            }
        }

        return false;
    }

    private int FindIntersection(int slot, in PreparedTriangle triangle, V3 minimum, V3 maximum, IReadOnlySet<int>? excluded, int self)
    {
        var node = nodes[slot];
        if (!Overlaps(minimum, maximum, node.Minimum, node.Maximum))
        {
            return -1;
        }

        if (!node.IsLeaf)
        {
            for (var child = node.Start; child < node.Start + node.ChildCount; child++)
            {
                var hit = FindIntersection(child, triangle, minimum, maximum, excluded, self);
                if (hit >= 0)
                {
                    return hit;
                }
            }

            return -1;
        }

        var rejected = CollisionLeafMask.Reject(node, minimum, maximum);
        for (var offset = node.Start; offset < node.Start + node.Count; offset++, rejected >>= 8)
        {
            if ((rejected & 255) != 0)
            {
                continue;
            }

            var face = order[offset];
            var skip = face == self || excluded?.Contains(face) == true;
            if (skip || source.Read(face) is not { } other)
            {
                continue;
            }

            if (Overlaps(minimum, maximum, other.Minimum, other.Maximum)
                && TriangleGeometryIntersection.Intersects(triangle, new PreparedTriangle(other)))
            {
                return face;
            }
        }

        return -1;
    }

    public void Update(IEnumerable<int> faces)
    {
        updatedLeaves.Clear();
        // Both edit guards reuse a set. Enumerate it directly to avoid boxing
        // an enumerator on every accepted collapse or refit.
        if (faces is HashSet<int> changed)
        {
            foreach (var face in changed)
            {
                UpdateFace(face);
            }

            return;
        }

        foreach (var face in faces)
        {
            UpdateFace(face);
        }
    }

    private void UpdateFace(int face)
    {
        var leaf = leaves[face];
        if (leaf < 0 || !updatedLeaves.Add(leaf))
        {
            return;
        }

        Span<CollisionLeafBounds> bounds = stackalloc CollisionLeafBounds[LeafCapacity];
        for (var slot = leaf; slot >= 0;)
        {
            var previous = nodes[slot];
            var minimum = new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            var maximum = minimum * -1;
            var separation = 0UL;
            if (!previous.IsLeaf)
            {
                IncludeChildren(previous.Start, previous.ChildCount, ref minimum, ref maximum);
            }
            else
            {
                for (var offset = previous.Start; offset < previous.Start + previous.Count; offset++)
                {
                    var triangle = source.Read(order[offset]);
                    var faceBounds = triangle.HasValue
                        ? new CollisionLeafBounds(triangle.Value.Minimum, triangle.Value.Maximum)
                        : new CollisionLeafBounds(new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity),
                            new V3(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity));
                    bounds[offset - previous.Start] = faceBounds;
                    Include(faceBounds.Low, faceBounds.High, ref minimum, ref maximum);
                }

                separation = CollisionLeafMask.Pack(bounds[..previous.Count], minimum, maximum);
            }

            if (minimum == previous.Minimum && maximum == previous.Maximum)
            {
                if (previous.Separation != separation)
                {
                    nodes[slot] = previous with
                    {
                        Separation = separation
                    };
                }

                break;
            }

            nodes[slot] = previous with
            {
                Minimum = minimum,
                Maximum = maximum,
                Separation = separation
            };
            slot = previous.Parent;
        }
    }

    private void Build(int slot, int parent, int start, int count, IList<double>? centres,
        PooledBuffer<CollisionBuildTriangle>? cache, CancellationToken cancellation,
        Action<int>? progress, ref int indexed)
    {
        cancellation.ThrowIfCancellationRequested();
        var minimum = new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
        var maximum = minimum * -1;
        // A subtree owns disjoint face IDs. Until each leaf is emitted its
        // reverse lookup can address a bounded cache, even after partitioning.
        var cached = cache != null && count <= cache.Count;
        if (cached && leaves[order[start]] < 0)
        {
            for (var index = 0; index < count; index++)
            {
                var face = order[start + index];
                cancellation.ThrowIfCancellationRequested();
                cache![index] = new CollisionBuildTriangle(source.Read(face)!.Value);
                leaves[face] = index;
            }
        }

        Span<CollisionLeafBounds> bounds = stackalloc CollisionLeafBounds[LeafCapacity];
        if (centres != null || count <= LeafCapacity)
        {
            for (var offset = start; offset < start + count; offset++)
            {
                cancellation.ThrowIfCancellationRequested();
                var face = order[offset];
                var triangle = cached ? cache![leaves[face]] : new CollisionBuildTriangle(source.Read(face)!.Value);
                var low = triangle.Low;
                var high = triangle.High;
                Include(low, high, ref minimum, ref maximum);
                if (count <= LeafCapacity)
                {
                    bounds[offset - start] = new CollisionLeafBounds(low, high);
                }
            }
        }

        if (count <= LeafCapacity)
        {
            for (var offset = start; offset < start + count; offset++)
            {
                leaves[order[offset]] = slot;
            }

            nodes[slot] = new TriangleCollisionNode(minimum, maximum, start, count, parent,
                CollisionLeafMask.Pack(bounds[..count], minimum, maximum));
            indexed += count;
            progress?.Invoke(indexed);
            return;
        }

        // Split the longest axis into quarters. Finish small subtrees with
        // binary splits to avoid very small leaves. Morton order needs no sort.
        var childCount = count > 4 * LeafCapacity ? 4 : 2;
        if (centres != null)
        {
            Partition(start, count, childCount, maximum - minimum, centres, cache, cancellation);
        }

        var firstChild = nodes.Count;
        for (var child = 0; child < childCount; child++)
        {
            nodes.Add(default);
        }

        var offsetInNode = 0;
        for (var child = 0; child < childCount; child++)
        {
            var end = ChildEnd(count, childCount, child);
            Build(firstChild + child, slot, start + offsetInNode, end - offsetInNode,
                centres, cache, cancellation, progress, ref indexed);
            offsetInNode = end;
        }

        if (centres == null)
        {
            IncludeChildren(firstChild, childCount, ref minimum, ref maximum);
        }

        nodes[slot] = new TriangleCollisionNode(minimum, maximum, firstChild, -childCount, parent);
    }

    private int ChildEnd(int count, int childCount, int child)
    {
        // Match the median in each half, including an odd upper half.
        var half = count / 2;
        if (childCount == 2)
        {
            return child == 0 ? half : count;
        }

        return child switch
        {
            0 => half / 2,
            1 => half,
            2 => half + (count - half) / 2,
            _ => count
        };
    }

    private void Partition(int start, int count, int childCount, V3 extent, IList<double> centres,
        PooledBuffer<CollisionBuildTriangle>? cache, CancellationToken cancellation)
    {
        var axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
        var cached = cache != null && count <= cache.Count;
        for (var offset = start; offset < start + count; offset++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = order[offset];
            V3 centre;
            if (cached)
            {
                centre = cache![leaves[face]].Sum;
            }
            else
            {
                var triangle = source.Read(face)!.Value;
                centre = triangle.A + triangle.B + triangle.C;
            }

            centres[offset] = axis == 0 ? centre.X : axis == 1 ? centre.Y : centre.Z;
        }

        TriangleMedianPartition.Select(order, start, count, centres, cancellation);
        if (childCount == 4)
        {
            var half = count / 2;
            TriangleMedianPartition.Select(order, start, half, centres, cancellation);
            TriangleMedianPartition.Select(order, start + half, count - half, centres, cancellation);
        }
    }

    private void IncludeChildren(int first, int count, ref V3 minimum, ref V3 maximum)
    {
        for (var slot = first; slot < first + count; slot++)
        {
            var child = nodes[slot];
            Include(child.Minimum, child.Maximum, ref minimum, ref maximum);
        }
    }

    private void Include(V3 low, V3 high, ref V3 minimum, ref V3 maximum)
    {
        minimum = new V3(Math.Min(minimum.X, low.X), Math.Min(minimum.Y, low.Y), Math.Min(minimum.Z, low.Z));
        maximum = new V3(Math.Max(maximum.X, high.X), Math.Max(maximum.Y, high.Y), Math.Max(maximum.Z, high.Z));
    }

    private bool Overlaps(V3 lowA, V3 highA, V3 lowB, V3 highB)
    {
        // Keep the epsilon on the indexed bounds. Moving it to the query
        // would change rounding at nearly touching faces.
        if (Vector128.IsHardwareAccelerated)
        {
            var epsilon = Vector128.Create(1e-8);
            var belowHigh = Vector128.LessThanOrEqual(Vector128.Create(lowA.X, lowA.Y), Vector128.Create(highB.X, highB.Y) + epsilon);
            var aboveLow = Vector128.GreaterThanOrEqual(Vector128.Create(highA.X, highA.Y), Vector128.Create(lowB.X, lowB.Y) - epsilon);
            var overlapsXY = Vector128.EqualsAll((belowHigh & aboveLow).AsInt64(), Vector128.Create(-1L));
            var overlapsZ = lowA.Z <= highB.Z + 1e-8 && highA.Z >= lowB.Z - 1e-8;
            return overlapsXY && overlapsZ;
        }

        var x = lowA.X <= highB.X + 1e-8 && highA.X >= lowB.X - 1e-8;
        var y = lowA.Y <= highB.Y + 1e-8 && highA.Y >= lowB.Y - 1e-8;
        var z = lowA.Z <= highB.Z + 1e-8 && highA.Z >= lowB.Z - 1e-8;
        return x && y && z;
    }

    public void Dispose()
    {
        scratch?.Dispose();
        leafBuffer?.Dispose();
    }
}
