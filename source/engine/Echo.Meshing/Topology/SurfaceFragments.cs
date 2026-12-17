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
        using var snapshot = new SurfaceGeometrySnapshot(source, cancellation);
        var reader = snapshot.Reader;
        // A single reservation covers parent links, area, count and remap.
        // Without it, retain the existing page-backed scratch path.
        var vertices = source.Vertices.Count;
        using var reservation = scratch?.TryReserveMemory(20L * vertices + 256);
        var pages = reservation == null ? scratch : null;
        var parents = new FragmentBuffer<int>(vertices, pages, new IntRecordCodec(), cancellation);
        for (var index = 0; index < vertices; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            parents[index] = index;
        }

        var completed = 0L;
        foreach (var face in reader.EnumerateFaces(cancellation))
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

        var counts = new FragmentBuffer<int>(vertices, pages, new IntRecordCodec(), cancellation);
        var areas = new FragmentBuffer<double>(vertices, pages, new DoubleRecordCodec(), cancellation);
        var largest = 0;
        foreach (var face in reader.EnumerateFaces(cancellation))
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
        var remap = new FragmentBuffer<int>(vertices, pages, new IntRecordCodec(), cancellation, -1);
        foreach (var face in reader.EnumerateFaces(cancellation))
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

    private static int Root(FragmentBuffer<int> parents, int vertex)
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
}
