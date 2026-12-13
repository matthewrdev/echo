using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Repair;

internal static class SurfaceExteriorBoundaries
{
    public static HashSet<SurfaceBoundaryLoop> Find(Surface mesh, IReadOnlyList<SurfaceBoundaryLoop> boundaries,
        CancellationToken cancellation, WorkBuffers? work)
    {
        using var scratch = work?.CreateScope(preferResident: true);
        using var parentsBuffer = scratch == null ? new PooledBuffer<int>(mesh.Vertices.Count, -1) : null;
        IList<int> parents = scratch?.Filled(mesh.Vertices.Count, -1, new IntRecordCodec())
            ?? parentsBuffer!;
        var reader = new SurfaceGeometryReader(mesh);
        for (var index = 0; index < mesh.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = reader.Face(index);
            Join(parents, face.A, face.B);
            Join(parents, face.B, face.C);
        }

        var largest = new Dictionary<int, SurfaceBoundaryLoop>();
        var perimeters = new Dictionary<int, double>();
        var counts = new Dictionary<int, int>();
        foreach (var boundary in boundaries)
        {
            cancellation.ThrowIfCancellationRequested();
            var component = Root(parents, boundary.Vertices[0]);
            var perimeter = 0d;
            for (var index = 0; index < boundary.Vertices.Count; index++)
            {
                perimeter += (reader.Vertex(boundary.Vertices[index])
                    - reader.Vertex(boundary.Vertices[(index + 1) % boundary.Vertices.Count])).Length;
            }

            counts[component] = counts.GetValueOrDefault(component) + 1;
            if (!perimeters.TryGetValue(component, out var previous) || perimeter > previous)
            {
                perimeters[component] = perimeter;
                largest[component] = boundary;
            }
        }

        var result = new HashSet<SurfaceBoundaryLoop>();
        foreach (var pair in largest)
        {
            var boundary = pair.Value;
            var origin = reader.Vertex(boundary.Vertices[0]);
            var patchNormal = new V3();
            for (var index = 0; index < boundary.Vertices.Count; index++)
            {
                patchNormal += (reader.Vertex(boundary.Vertices[(index + 1) % boundary.Vertices.Count]) - origin)
                    .Cross(reader.Vertex(boundary.Vertices[index]) - origin);
            }

            // Preserve each open scan's dominant perimeter. A single inward
            // boundary can instead be the only hole in an otherwise closed shell.
            if (counts[pair.Key] > 1 || patchNormal.Dot(boundary.AdjacentNormal) <= 0)
            {
                result.Add(boundary);
            }
        }

        return result;
    }

    private static int Root(IList<int> parents, int vertex)
    {
        while (parents[vertex] >= 0)
        {
            var parent = parents[vertex];
            if (parents[parent] >= 0)
            {
                parents[vertex] = parents[parent];
            }

            vertex = parent;
        }

        return vertex;
    }

    private static void Join(IList<int> parents, int first, int second)
    {
        first = Root(parents, first);
        second = Root(parents, second);
        if (first == second)
        {
            return;
        }

        if (parents[first] > parents[second])
        {
            var swap = first;
            first = second;
            second = swap;
        }

        parents[first] += parents[second];
        parents[second] = first;
    }
}
