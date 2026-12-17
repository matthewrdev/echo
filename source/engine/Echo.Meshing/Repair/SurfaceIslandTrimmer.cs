using System.Buffers;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Repair;

public static class SurfaceIslandTrimmer
{
    public static SurfaceIslandTrimResult Trim(Surface source, IslandTrimMode mode, double minimumAreaPercent, CancellationToken cancellation, WorkBuffers? work = null, Action<OperationProgress>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (!double.IsFinite(minimumAreaPercent) || minimumAreaPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumAreaPercent));
        }

        if (mode == IslandTrimMode.Off)
        {
            return new SurfaceIslandTrimResult { Surface = source };
        }

        if (source.SourceImages.Count != 0 && source.SourceImages.Count != source.Faces.Count)
        {
            throw new ArgumentException("Photograph assignments must be empty or match the face count.", nameof(source));
        }

        if (source.Faces.Count == 0)
        {
            return new SurfaceIslandTrimResult { Surface = source, InputComponents = 0 };
        }

        using var scratch = work?.CreateScope(preferResident: true);
        var reader = new SurfaceGeometryReader(source);
        var parents = BuildComponents(source, cancellation, scratch, progress);
        IList<double> areas = scratch?.Filled(source.Faces.Count, 0d, new DoubleRecordCodec()) ?? new double[source.Faces.Count];
        var faceIndex = 0;
        foreach (var face in reader.EnumerateFaces(cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            var index = faceIndex++;
            parents[index] = Root(parents, index);
            var origin = reader.Vertex(face.A);
            areas[parents[index]] += (reader.Vertex(face.B) - origin)
                .Cross(reader.Vertex(face.C) - origin).Length * .5;
        }

        var largest = parents[0];
        for (var index = 0; index < areas.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (areas[index] > areas[largest])
            {
                largest = index;
            }
        }

        var threshold = areas[largest] * minimumAreaPercent / 100;
        IList<bool> remove = scratch?.Filled(areas.Count, false, new BoolRecordCodec()) ?? new bool[areas.Count];
        var componentCount = 0;
        var removedCount = 0;
        var removedArea = 0d;
        for (var index = 0; index < areas.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (parents[index] != index)
            {
                continue;
            }

            componentCount++;
            remove[index] = index != largest && (mode == IslandTrimMode.Main || areas[index] < threshold);
            if (remove[index])
            {
                removedCount++;
                removedArea += areas[index];
            }
        }

        var result = removedCount == 0 ? source : CopyRetainedFaces(source, parents, remove, cancellation, work);
        return new SurfaceIslandTrimResult
        {
            Surface = result,
            InputComponents = componentCount,
            RemovedComponents = removedCount,
            RemovedFaces = source.Faces.Count - result.Faces.Count,
            RemovedArea = removedArea
        };
    }

    private static IList<int> BuildComponents(Surface source, CancellationToken cancellation, WorkBuffers? work, Action<OperationProgress>? progress)
    {
        using var scratch = work?.CreateScope(preferResident: true);
        var reader = new SurfaceGeometryReader(source);
        // Weld only exact positions for connectivity. Keep the original vertices
        // and photograph seams in the output; never bridge a physical gap.
        var positions = new BinaryHashIndex<V3, int>(source.Vertices.Count, new PositionKeyCodec(), new IntRecordCodec(), scratch, cancellation);
        IList<int> welded = scratch?.Filled(source.Vertices.Count, 0, new IntRecordCodec()) ?? new int[source.Vertices.Count];
        var buffer = ArrayPool<V3>.Shared.Rent(4096);
        try
        {
            for (var start = 0; start < welded.Count;)
            {
                cancellation.ThrowIfCancellationRequested();
                var length = Math.Min(buffer.Length, welded.Count - start);
                reader.ReadVertices(start, buffer.AsSpan(0, length));
                for (var index = 0; index < length; index++)
                {
                    var point = buffer[index];
                    if (!positions.TryGetValue(point, out var id))
                    {
                        id = positions.Count;
                        positions.Add(point, id);
                    }

                    welded[start + index] = id;
                }

                start += length;
            }
        }
        finally
        {
            ArrayPool<V3>.Shared.Return(buffer);
        }

        IList<int> parents = work?.List(new IntRecordCodec()) ?? new List<int>(source.Faces.Count);
        for (var index = 0; index < source.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            parents.Add(index);
        }

        using var sizesBuffer = scratch == null ? new PooledBuffer<int>(parents.Count, 1) : null;
        IList<int> sizes = scratch?.Filled(parents.Count, 1, new IntRecordCodec()) ?? sizesBuffer!;
        var edges = new BinaryHashIndex<SurfaceEdge, int>(source.Faces.Count, new SurfaceEdgeRecordCodec(), new IntRecordCodec(), scratch, cancellation, SurfaceEdgeHash.Bucket);
        var faceIndex = 0;
        foreach (var face in reader.EnumerateFaces(cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            var index = faceIndex++;
            if (index % 10000 == 0)
            {
                progress?.Invoke(new OperationProgress("Island connectivity", "Connecting triangles across shared edges…", index, source.Faces.Count, "triangles"));
            }

            for (var corner = 0; corner < 3; corner++)
            {
                var a = welded[face[corner]];
                var b = welded[face[(corner + 1) % 3]];
                if (a == b)
                {
                    continue;
                }

                var edge = new SurfaceEdge(Math.Min(a, b), Math.Max(a, b));
                if (edges.TryGetValue(edge, out var neighbour))
                {
                    var first = Root(parents, index);
                    var second = Root(parents, neighbour);
                    if (first == second)
                    {
                        continue;
                    }

                    if (sizes[first] < sizes[second])
                    {
                        parents[first] = second;
                        sizes[second] += sizes[first];
                    }
                    else
                    {
                        parents[second] = first;
                        sizes[first] += sizes[second];
                    }
                }
                else
                {
                    edges.Add(edge, index);
                }
            }
        }

        return parents;
    }

    private static Surface CopyRetainedFaces(Surface source, IList<int> parents, IList<bool> remove, CancellationToken cancellation, WorkBuffers? work)
    {
        using var scratch = work?.CreateScope(preferResident: true);
        var reader = new SurfaceGeometryReader(source);
        var result = work?.Surface() ?? new Surface();
        var writer = new BufferedSurfaceGeometryWriter(result);
        Span<int> output = stackalloc int[3];
        using var remapBuffer = scratch == null ? new PooledBuffer<int>(source.Vertices.Count, -1) : null;
        IList<int> remap = scratch?.Filled(source.Vertices.Count, -1, new IntRecordCodec()) ?? remapBuffer!;
        var faceIndex = 0;
        foreach (var face in reader.EnumerateFaces(cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            var index = faceIndex++;
            if (remove[parents[index]])
            {
                continue;
            }

            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = face[corner];
                var mapped = remap[vertex];
                if (mapped < 0)
                {
                    mapped = writer.AddVertex(reader.Vertex(vertex));
                    remap[vertex] = mapped;
                }

                output[corner] = mapped;
            }

            writer.AddFace(new SurfaceTriangleVertices(output[0], output[1], output[2]));
            if (source.SourceImages.Count > 0)
            {
                result.SourceImages.Add(source.SourceImages[index]);
            }
        }

        writer.Flush();
        return result;
    }

    private static int Root(IList<int> parents, int face)
    {
        while (true)
        {
            var parent = parents[face];
            if (parent == face)
            {
                return face;
            }

            var grandparent = parents[parent];
            parents[face] = grandparent;
            face = grandparent;
        }
    }
}
