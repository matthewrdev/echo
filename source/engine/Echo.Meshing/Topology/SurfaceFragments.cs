using System.Buffers;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Meshing.Topology;

internal static class SurfaceFragments
{
    public static Surface RemoveSmall(Surface source, double voxelSize, CancellationToken cancellation, WorkBuffers? work = null,
        Action<OperationProgress>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        using var scratch = work?.CreateScope(preferResident: true);
        progress?.Invoke(new OperationProgress("Fragment cleanup", "Linking connected surface fragments…", 0, source.Faces.Count * 3L, "triangles"));
        var reader = new SurfaceGeometryReader(source);
        IList<int> parents = scratch?.List(new IntRecordCodec()) ?? new List<int>(source.Vertices.Count);
        for (var index = 0; index < source.Vertices.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            parents.Add(index);
        }

        var completed = 0L;
        foreach (var face in ReadFaces(reader, source.Faces.Count, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            var a = Root(parents, face[0]);
            for (var corner = 1; corner < 3; corner++)
            {
                var b = Root(parents, face[corner]);
                if (a != b)
                {
                    parents[Math.Max(a, b)] = Math.Min(a, b);
                    a = Math.Min(a, b);
                }
            }

            Report("Linking connected surface fragments…");
        }

        IList<int> counts = scratch?.Filled(parents.Count, 0, new IntRecordCodec()) ?? new int[parents.Count];
        IList<double> areas = scratch?.Filled(parents.Count, 0d, new DoubleRecordCodec()) ?? new double[parents.Count];
        var largest = 0;
        foreach (var face in ReadFaces(reader, source.Faces.Count, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            var root = Root(parents, face[0]);
            var origin = reader.Vertex(face.A);
            areas[root] += (reader.Vertex(face.B) - origin).Cross(reader.Vertex(face.C) - origin).Length * .5;
            counts[root]++;
            if (areas[root] > areas[largest])
            {
                largest = root;
            }

            Report("Measuring connected surface fragments…");
        }

        var result = work?.Surface() ?? new Surface();
        var writer = new BufferedSurfaceGeometryWriter(result);
        Span<int> output = stackalloc int[3];
        using var remapBuffer = scratch == null ? new PooledBuffer<int>(source.Vertices.Count, -1) : null;
        IList<int> remap = scratch?.Filled(source.Vertices.Count, -1, new IntRecordCodec()) ?? remapBuffer!;
        foreach (var face in ReadFaces(reader, source.Faces.Count, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            Report("Removing small surface fragments…");
            var root = Root(parents, face[0]);
            var smallFragment = root != largest && counts[root] <= 64 && areas[root] < voxelSize * voxelSize * 4;
            if (smallFragment)
            {
                continue;
            }

            for (var corner = 0; corner < 3; corner++)
            {
                var vertex = face[corner];
                var index = remap[vertex];
                if (index < 0)
                {
                    index = writer.AddVertex(reader.Vertex(vertex));
                    remap[vertex] = index;
                }

                output[corner] = index;
            }

            writer.AddFace(new SurfaceTriangleVertices(output[0], output[1], output[2]));
        }

        writer.Flush();
        progress?.Invoke(new OperationProgress("Fragment cleanup", "Surface fragment cleanup complete.", completed, completed, "triangles"));
        return result;

        void Report(string message)
        {
            if (++completed % 65536 == 0)
            {
                progress?.Invoke(new OperationProgress("Fragment cleanup", message, completed, source.Faces.Count * 3L, "triangles"));
            }
        }
    }

    private static int Root(IList<int> parents, int vertex)
    {
        while (true)
        {
            var parent = parents[vertex];
            if (parent == vertex)
            {
                return vertex;
            }

            var grandparent = parents[parent];
            parents[vertex] = grandparent;
            vertex = grandparent;
        }
    }

    private static IEnumerable<SurfaceTriangleVertices> ReadFaces(SurfaceGeometryReader reader, int count, CancellationToken cancellation)
    {
        var buffer = ArrayPool<SurfaceTriangleVertices>.Shared.Rent(4096);
        try
        {
            for (var start = 0; start < count;)
            {
                cancellation.ThrowIfCancellationRequested();
                var length = Math.Min(buffer.Length, count - start);
                reader.ReadFaces(start, buffer.AsSpan(0, length));
                for (var index = 0; index < length; index++)
                {
                    yield return buffer[index];
                }

                start += length;
            }
        }
        finally
        {
            ArrayPool<SurfaceTriangleVertices>.Shared.Return(buffer);
        }
    }
}
