using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Geometry;

// A fixed-topology BVH whose leaf bounds follow committed geometry changes.
// Queries read current triangles, never stale copies of moved vertices.
public sealed class MutableTriangleIndex : IDisposable
{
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

            using var buildWork = scratch?.CreateScope(preferResident: true);
            // For sparse edits, build once in spatial order instead of decoding
            // every face twice at every tree level. Missing faces require the
            // regular path so their leaf slots retain the absent sentinel.
            if (sparseEdits && order.Count == source.Count && order.Count > 0)
            {
                TriangleMortonOrder.Sort(source, order, leaves, minimum, maximum, buildWork, cancellation);
                var completed = 0;
                Build(0, order.Count, -1, null, cancellation, progress, ref completed);
                return;
            }

            using var centreBuffer = buildWork == null ? new PooledBuffer<double>(order.Count) : null;
            IList<double> centres = buildWork?.Filled(order.Count, 0d, new DoubleRecordCodec(), cancellation)
                ?? centreBuffer!;
            if (order.Count > 0)
            {
                var indexed = 0;
                Build(0, order.Count, -1, centres, cancellation, progress, ref indexed);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public bool Intersects(TriangleGeometry triangle, IReadOnlySet<int> excluded)
        => nodes.Count > 0 && Intersects(0, triangle, triangle.Minimum, triangle.Maximum, excluded);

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

        Span<V3> lows = stackalloc V3[triangles.Length];
        Span<V3> highs = stackalloc V3[triangles.Length];
        var minimum = triangles[0].Minimum;
        var maximum = triangles[0].Maximum;
        for (var index = 0; index < triangles.Length; index++)
        {
            lows[index] = triangles[index].Minimum;
            highs[index] = triangles[index].Maximum;
            Include(lows[index], highs[index], ref minimum, ref maximum);
        }

        // Median splits keep the depth below 32 for an int-sized face count.
        Span<int> pending = stackalloc int[32];
        pending[0] = 0;
        var count = 1;
        while (count > 0)
        {
            var node = nodes[pending[--count]];
            if (!Overlaps(minimum, maximum, node.Minimum, node.Maximum))
            {
                continue;
            }

            if (node.Left >= 0)
            {
                pending[count++] = node.Right;
                pending[count++] = node.Left;
                continue;
            }

            for (var offset = node.Start; offset < node.Start + node.Count; offset++)
            {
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

                for (var index = 0; index < triangles.Length; index++)
                {
                    if (Overlaps(lows[index], highs[index], low, high)
                        && TriangleGeometryIntersection.Intersects(triangles[index], other))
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
        var excluded = new HashSet<int>();
        for (var face = 0; face < source.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            excluded.Clear();
            excluded.Add(face);
            if (source.Read(face) is { } triangle && Intersects(triangle, excluded))
            {
                return true;
            }
        }

        return false;
    }

    private bool Intersects(int slot, TriangleGeometry triangle, V3 minimum, V3 maximum, IReadOnlySet<int> excluded)
    {
        var node = nodes[slot];
        if (!Overlaps(minimum, maximum, node.Minimum, node.Maximum))
        {
            return false;
        }

        if (node.Left >= 0)
        {
            return Intersects(node.Left, triangle, minimum, maximum, excluded)
                || Intersects(node.Right, triangle, minimum, maximum, excluded);
        }

        for (var offset = node.Start; offset < node.Start + node.Count; offset++)
        {
            var face = order[offset];
            if (excluded.Contains(face) || source.Read(face) is not { } other)
            {
                continue;
            }

            if (Overlaps(minimum, maximum, other.Minimum, other.Maximum)
                && TriangleGeometryIntersection.Intersects(triangle, other))
            {
                return true;
            }
        }

        return false;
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

        for (var slot = leaf; slot >= 0; slot = nodes[slot].Parent)
        {
            var previous = nodes[slot];
            var minimum = new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            var maximum = minimum * -1;
            if (previous.Left >= 0)
            {
                Include(nodes[previous.Left].Minimum, nodes[previous.Left].Maximum, ref minimum, ref maximum);
                Include(nodes[previous.Right].Minimum, nodes[previous.Right].Maximum, ref minimum, ref maximum);
            }
            else
            {
                for (var offset = previous.Start; offset < previous.Start + previous.Count; offset++)
                {
                    if (source.Read(order[offset]) is { } triangle)
                    {
                        Include(triangle.Minimum, triangle.Maximum, ref minimum, ref maximum);
                    }
                }
            }

            if (minimum == previous.Minimum && maximum == previous.Maximum)
            {
                break;
            }

            nodes[slot] = previous with
            {
                Minimum = minimum,
                Maximum = maximum
            };
        }
    }

    private int Build(int start, int count, int parent, IList<double>? centres, CancellationToken cancellation,
        Action<int>? progress, ref int indexed)
    {
        cancellation.ThrowIfCancellationRequested();
        var minimum = new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
        var maximum = minimum * -1;
        if (centres != null || count <= 12)
        {
            for (var offset = start; offset < start + count; offset++)
            {
                cancellation.ThrowIfCancellationRequested();
                var triangle = source.Read(order[offset])!.Value;
                Include(triangle.Minimum, triangle.Maximum, ref minimum, ref maximum);
            }
        }

        var slot = nodes.Count;
        nodes.Add(default);
        var left = -1;
        var right = -1;
        if (count > 12)
        {
            if (centres != null)
            {
                var extent = maximum - minimum;
                var axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
                for (var offset = start; offset < start + count; offset++)
                {
                    var triangle = source.Read(order[offset])!.Value;
                    var centre = triangle.A + triangle.B + triangle.C;
                    centres[offset] = axis == 0 ? centre.X : axis == 1 ? centre.Y : centre.Z;
                }

                TriangleMedianPartition.Select(order, start, count, centres, cancellation);
            }

            left = Build(start, count / 2, slot, centres, cancellation, progress, ref indexed);
            right = Build(start + count / 2, count - count / 2, slot, centres, cancellation, progress, ref indexed);
            if (centres == null)
            {
                var first = nodes[left];
                var second = nodes[right];
                minimum = first.Minimum;
                maximum = first.Maximum;
                Include(second.Minimum, second.Maximum, ref minimum, ref maximum);
            }
        }
        else
        {
            for (var offset = start; offset < start + count; offset++)
            {
                leaves[order[offset]] = slot;
            }

            indexed += count;
            progress?.Invoke(indexed);
        }

        nodes[slot] = new TriangleCollisionNode(minimum, maximum, start, count, left, right, parent);
        return slot;
    }

    private void Include(V3 low, V3 high, ref V3 minimum, ref V3 maximum)
    {
        minimum = new V3(Math.Min(minimum.X, low.X), Math.Min(minimum.Y, low.Y), Math.Min(minimum.Z, low.Z));
        maximum = new V3(Math.Max(maximum.X, high.X), Math.Max(maximum.Y, high.Y), Math.Max(maximum.Z, high.Z));
    }

    private bool Overlaps(V3 lowA, V3 highA, V3 lowB, V3 highB)
    {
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
